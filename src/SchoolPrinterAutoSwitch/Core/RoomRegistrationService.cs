namespace SchoolPrinterAutoSwitch.Core;

/// <summary>
/// Manages room registrations, enforces 1-to-1-to-1 uniqueness (UsbSerial, RoomName, OwnedQueueName),
/// separates VERIFIED live registrations from UNVERIFIED_OFFLINE pre-registrations,
/// publishes lock-free immutable ConfigurationSnapshots stamped with ConfigGeneration,
/// and notifies DeviceChangeCoordinator whenever a mutation occurs (Section 6, NEW-H-03, NEW-M-04, NEW-M-07).
/// </summary>
public sealed class RoomRegistrationService
{
    private readonly object _syncRoot = new();
    private readonly IRoomRegistryStore _store;
    private readonly IDiagnosticLogger _logger;
    private ConfigurationSnapshot _currentSnapshot;
    private long _configGeneration;

    public event EventHandler<ConfigurationSnapshot>? ConfigurationChanged;

    public RoomRegistrationService(IRoomRegistryStore store, IDiagnosticLogger logger)
    {
        _store = store ?? throw new ArgumentNullException(nameof(store));
        _logger = logger ?? throw new ArgumentNullException(nameof(logger));

        var doc = _store.LoadOrQuarantine(out bool wasQuarantined, out string? quarantineMessage);
        _configGeneration = Math.Max(1, doc.ConfigGeneration);
        _currentSnapshot = ConfigurationSnapshot.Create(
            _configGeneration,
            doc.Registrations,
            wasQuarantined,
            quarantineMessage);
    }

    public ConfigurationSnapshot GetCurrentSnapshot()
    {
        lock (_syncRoot)
        {
            return _currentSnapshot;
        }
    }

    public long CurrentConfigGeneration => Interlocked.Read(ref _configGeneration);

    /// <summary>
    /// Registers or updates a room binding.
    /// Live connected printers are saved as VERIFIED; offline historical PnP records are saved as UNVERIFIED_OFFLINE.
    /// </summary>
    public (bool IsSuccess, string Message, ConfigurationSnapshot Snapshot) RegisterOrUpdateRoom(
        string rawUsbSerial,
        string rawRoomName,
        string rawOwnedQueueName,
        bool isLiveConnectedAndVerified,
        string? verifiedPort = null,
        Guid? containerId = null,
        bool allowOverwriteExistingSerial = false)
    {
        if (!PhysicalRootCounter.TryValidateHardwareSerial(
                PhysicalRootCounter.CanonG2010VidPidPrefix + (rawUsbSerial?.Trim() ?? string.Empty),
                out _,
                out string normalizedSerial,
                out string serialError))
        {
            return (false, serialError, GetCurrentSnapshot());
        }

        string roomName = rawRoomName?.Trim() ?? string.Empty;
        if (string.IsNullOrWhiteSpace(roomName))
        {
            return (false, "Room Name cannot be empty.", GetCurrentSnapshot());
        }

        string ownedQueueName = rawOwnedQueueName?.Trim() ?? string.Empty;
        if (string.IsNullOrWhiteSpace(ownedQueueName))
        {
            return (false, "Owned Windows Printer Queue Name cannot be empty.", GetCurrentSnapshot());
        }

        ConfigurationSnapshot newSnapshot;
        lock (_syncRoot)
        {
            var existingBySerial = _currentSnapshot.BySerial.TryGetValue(normalizedSerial, out var serialMatch)
                ? serialMatch
                : null;

            if (existingBySerial is not null && !allowOverwriteExistingSerial)
            {
                return (false, $"USB Serial '{normalizedSerial}' is already registered to room '{existingBySerial.RoomName}'. Explicit confirmation is required to update it.", _currentSnapshot);
            }

            if (_currentSnapshot.ByRoomName.TryGetValue(roomName, out var roomMatch) &&
                !string.Equals(roomMatch.UsbSerial, normalizedSerial, StringComparison.OrdinalIgnoreCase))
            {
                return (false, $"Room Name '{roomName}' is already assigned to USB Serial '{roomMatch.UsbSerial}'. Each room must map to a unique physical printer.", _currentSnapshot);
            }

            if (_currentSnapshot.ByOwnedQueueName.TryGetValue(ownedQueueName, out var queueMatch) &&
                !string.Equals(queueMatch.UsbSerial, normalizedSerial, StringComparison.OrdinalIgnoreCase))
            {
                return (false, $"Windows Printer Queue '{ownedQueueName}' is already owned by Room '{queueMatch.RoomName}' (Serial '{queueMatch.UsbSerial}'). Cross-room queue sharing is prohibited.", _currentSnapshot);
            }

            var now = DateTimeOffset.UtcNow;
            var verificationStatus = isLiveConnectedAndVerified
                ? VerificationStatus.Verified
                : VerificationStatus.UnverifiedOffline;

            var updatedRecord = new PrinterRegistration
            {
                UsbSerial = normalizedSerial,
                RoomName = roomName,
                OwnedQueueName = ownedQueueName,
                VerificationStatus = verificationStatus,
                LastVerifiedQueueName = isLiveConnectedAndVerified ? ownedQueueName : existingBySerial?.LastVerifiedQueueName,
                LastVerifiedPort = isLiveConnectedAndVerified ? verifiedPort : existingBySerial?.LastVerifiedPort,
                ContainerId = containerId?.ToString() ?? existingBySerial?.ContainerId,
                RegisteredAtUtc = existingBySerial?.RegisteredAtUtc ?? now,
                LastVerifiedAtUtc = isLiveConnectedAndVerified ? now : existingBySerial?.LastVerifiedAtUtc
            };

            var nextList = _currentSnapshot.BySerial.Values
                .Where(r => !string.Equals(r.UsbSerial, normalizedSerial, StringComparison.OrdinalIgnoreCase))
                .Append(updatedRecord)
                .OrderBy(r => r.RoomName, StringComparer.OrdinalIgnoreCase)
                .ToList();

            newSnapshot = PersistAndSwapLocked(nextList, "REGISTRATION_SAVED", $"Saved registration for Serial '{normalizedSerial}' -> Room '{roomName}' ({verificationStatus}).");
        }

        ConfigurationChanged?.Invoke(this, newSnapshot);
        return (true, $"Registered Serial '{normalizedSerial}' to Room '{roomName}' ({(isLiveConnectedAndVerified ? "VERIFIED" : "UNVERIFIED_OFFLINE")}).", newSnapshot);
    }

    /// <summary>
    /// Upgrades an UNVERIFIED_OFFLINE pre-registration to VERIFIED when physically connected and confirmed by the user (AC-19).
    /// </summary>
    public (bool IsSuccess, string Message, ConfigurationSnapshot Snapshot) ConfirmLiveVerification(
        string usbSerial,
        string liveQueueName,
        string livePortName,
        Guid? liveContainerId)
    {
        ConfigurationSnapshot newSnapshot;
        lock (_syncRoot)
        {
            if (!_currentSnapshot.BySerial.TryGetValue(usbSerial.Trim(), out var existing))
            {
                return (false, $"Serial '{usbSerial}' is not found in registrations.", _currentSnapshot);
            }

            if (_currentSnapshot.ByOwnedQueueName.TryGetValue(liveQueueName.Trim(), out var queueOwner) &&
                !string.Equals(queueOwner.UsbSerial, existing.UsbSerial, StringComparison.OrdinalIgnoreCase))
            {
                return (false, $"Cannot confirm queue '{liveQueueName}' because it is already owned by Room '{queueOwner.RoomName}' (Serial '{queueOwner.UsbSerial}').", _currentSnapshot);
            }

            var verifiedRecord = existing with
            {
                OwnedQueueName = liveQueueName.Trim(),
                VerificationStatus = VerificationStatus.Verified,
                LastVerifiedQueueName = liveQueueName.Trim(),
                LastVerifiedPort = livePortName.Trim().ToUpperInvariant(),
                ContainerId = liveContainerId?.ToString() ?? existing.ContainerId,
                LastVerifiedAtUtc = DateTimeOffset.UtcNow
            };

            var nextList = _currentSnapshot.BySerial.Values
                .Where(r => !string.Equals(r.UsbSerial, existing.UsbSerial, StringComparison.OrdinalIgnoreCase))
                .Append(verifiedRecord)
                .OrderBy(r => r.RoomName, StringComparer.OrdinalIgnoreCase)
                .ToList();

            newSnapshot = PersistAndSwapLocked(nextList, "OFFLINE_REGISTRATION_VERIFIED", $"Confirmed live verification for Serial '{existing.UsbSerial}' -> Room '{existing.RoomName}' on Queue '{liveQueueName}'.");
        }

        ConfigurationChanged?.Invoke(this, newSnapshot);
        return (true, $"Confirmed and verified Serial '{usbSerial}' for queue '{liveQueueName}'.", newSnapshot);
    }

    /// <summary>
    /// Confirms rebinding OwnedQueueName after a Windows queue rename or recreation (NEW-M-08 / AC-16).
    /// </summary>
    public (bool IsSuccess, string Message, ConfigurationSnapshot Snapshot) ConfirmQueueRebinding(
        string usbSerial,
        string newQueueName,
        string livePortName)
    {
        return ConfirmLiveVerification(usbSerial, newQueueName, livePortName, null);
    }

    /// <summary>
    /// Updates informational LastVerifiedPort / LastVerifiedAtUtc metadata after a dynamic USB port move without incrementing ConfigGeneration.
    /// </summary>
    public void RecordVerifiedPortMoveMetadata(string usbSerial, string resolvedQueueName, string resolvedPort)
    {
        lock (_syncRoot)
        {
            if (!_currentSnapshot.BySerial.TryGetValue(usbSerial, out var existing))
            {
                return;
            }

            if (string.Equals(existing.LastVerifiedPort, resolvedPort, StringComparison.OrdinalIgnoreCase) &&
                string.Equals(existing.LastVerifiedQueueName, resolvedQueueName, StringComparison.OrdinalIgnoreCase))
            {
                return;
            }

            var updated = existing with
            {
                LastVerifiedQueueName = resolvedQueueName,
                LastVerifiedPort = resolvedPort,
                LastVerifiedAtUtc = DateTimeOffset.UtcNow
            };

            var nextList = _currentSnapshot.BySerial.Values
                .Where(r => !string.Equals(r.UsbSerial, existing.UsbSerial, StringComparison.OrdinalIgnoreCase))
                .Append(updated)
                .OrderBy(r => r.RoomName, StringComparer.OrdinalIgnoreCase)
                .ToList();

            var doc = new ConfigurationDocument
            {
                SchemaVersion = 2,
                ConfigGeneration = _currentSnapshot.ConfigGeneration,
                UpdatedAtUtc = DateTimeOffset.UtcNow,
                Registrations = nextList
            };

            _store.SaveAtomically(doc);
            _currentSnapshot = ConfigurationSnapshot.Create(_currentSnapshot.ConfigGeneration, nextList);
        }
    }

    /// <summary>
    /// Deletes a registration by USB Serial and immediately invalidates any active scan/state (NEW-M-04, NEW-M-07).
    /// </summary>
    public (bool IsSuccess, string Message, ConfigurationSnapshot Snapshot) DeleteRegistration(string usbSerial)
    {
        ConfigurationSnapshot newSnapshot;
        string deletedRoom;
        lock (_syncRoot)
        {
            if (!_currentSnapshot.BySerial.TryGetValue(usbSerial.Trim(), out var existing))
            {
                return (false, $"USB Serial '{usbSerial}' was not found.", _currentSnapshot);
            }

            deletedRoom = existing.RoomName;
            var nextList = _currentSnapshot.BySerial.Values
                .Where(r => !string.Equals(r.UsbSerial, existing.UsbSerial, StringComparison.OrdinalIgnoreCase))
                .OrderBy(r => r.RoomName, StringComparer.OrdinalIgnoreCase)
                .ToList();

            newSnapshot = PersistAndSwapLocked(nextList, "REGISTRATION_DELETED", $"Deleted registration for Serial '{existing.UsbSerial}' (Room '{deletedRoom}').");
        }

        ConfigurationChanged?.Invoke(this, newSnapshot);
        return (true, $"Deleted registration for Serial '{usbSerial}' (Room '{deletedRoom}').", newSnapshot);
    }

    /// <summary>
    /// Restores configuration from printers.json.bak using the 7-step backup validation protocol (NEW-M-06 / AC-15).
    /// </summary>
    public (bool IsSuccess, string Message, ConfigurationSnapshot Snapshot) RestoreFromValidatedBackup()
    {
        ConfigurationSnapshot newSnapshot;
        string restoreMsg;
        lock (_syncRoot)
        {
            var (isSuccess, restoredDoc, message) = _store.RestoreFromBackup();
            restoreMsg = message;
            if (!isSuccess || restoredDoc is null)
            {
                _logger.Log(new DiagnosticLogEntry
                {
                    DetectionGen = 0,
                    ConfigGen = _currentSnapshot.ConfigGeneration,
                    EventType = "BACKUP_RESTORE_REJECTED",
                    DiagnosticCode = "INVALID_BACKUP_FILE",
                    Message = message
                });
                return (false, message, _currentSnapshot);
            }

            long nextGen = Interlocked.Increment(ref _configGeneration);
            var stampedDoc = restoredDoc with
            {
                ConfigGeneration = nextGen,
                UpdatedAtUtc = DateTimeOffset.UtcNow
            };
            _store.SaveAtomically(stampedDoc);

            newSnapshot = ConfigurationSnapshot.Create(nextGen, stampedDoc.Registrations, isCorruptQuarantined: false);
            _currentSnapshot = newSnapshot;

            _logger.Log(new DiagnosticLogEntry
            {
                DetectionGen = 0,
                ConfigGen = nextGen,
                EventType = "BACKUP_RESTORE_VERIFIED",
                DiagnosticCode = "BACKUP_RESTORED",
                Message = message
            });
        }

        ConfigurationChanged?.Invoke(this, newSnapshot);
        return (true, restoreMsg, newSnapshot);
    }

    private ConfigurationSnapshot PersistAndSwapLocked(
        List<PrinterRegistration> registrations,
        string eventType,
        string logMessage)
    {
        long nextGen = Interlocked.Increment(ref _configGeneration);
        var doc = new ConfigurationDocument
        {
            SchemaVersion = 2,
            ConfigGeneration = nextGen,
            UpdatedAtUtc = DateTimeOffset.UtcNow,
            Registrations = registrations
        };

        _store.SaveAtomically(doc);
        var snapshot = ConfigurationSnapshot.Create(nextGen, registrations, isCorruptQuarantined: false);
        _currentSnapshot = snapshot;

        _logger.Log(new DiagnosticLogEntry
        {
            DetectionGen = 0,
            ConfigGen = nextGen,
            EventType = eventType,
            DiagnosticCode = eventType,
            Message = logMessage
        });

        return snapshot;
    }
}

