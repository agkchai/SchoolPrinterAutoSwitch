using System.IO;
using System.Text;
using System.Text.Json;
using SchoolPrinterAutoSwitch.Core;

namespace SchoolPrinterAutoSwitch.Infrastructure;

/// <summary>
/// Implements crash-safe atomic JSON configuration persistence (.tmp flush + read-back -> .bak -> replace),
/// startup corrupt-file quarantine (printers.corrupted.<ts>.json), and 7-step backup restore validation
/// (Section 13, L-01, NEW-M-06, AC-15).
/// When isReadOnlyDryRun is true (DEV02-F-01), never creates directories, never creates/modifies JSON, .tmp, or .bak files,
/// and never renames or quarantines corrupt files on disk.
/// </summary>
public sealed class JsonConfigurationStore : IRoomRegistryStore
{
    private static readonly JsonSerializerOptions SerializerOptions = new()
    {
        WriteIndented = true,
        PropertyNameCaseInsensitive = true,
        AllowTrailingCommas = false,
        ReadCommentHandling = JsonCommentHandling.Disallow
    };

    private readonly object _fileLock = new();
    private readonly string _directoryPath;
    private readonly string _configFilePath;
    private readonly string _tempFilePath;
    private readonly string _backupFilePath;
    private readonly bool _isReadOnlyDryRun;

    public bool IsReadOnlyDryRun => _isReadOnlyDryRun;
    public string ConfigFilePath => _configFilePath;
    public string BackupFilePath => _backupFilePath;
    public string DirectoryPath => _directoryPath;

    public JsonConfigurationStore(string? customDirectoryPath = null, bool isReadOnlyDryRun = false)
    {
        _isReadOnlyDryRun = isReadOnlyDryRun;
        _directoryPath = string.IsNullOrWhiteSpace(customDirectoryPath)
            ? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "SchoolPrinterAutoSwitch")
            : customDirectoryPath;

        if (!_isReadOnlyDryRun)
        {
            Directory.CreateDirectory(_directoryPath);
        }

        _configFilePath = Path.Combine(_directoryPath, "printers.json");
        _tempFilePath = Path.Combine(_directoryPath, "printers.json.tmp");
        _backupFilePath = Path.Combine(_directoryPath, "printers.json.bak");
    }

    public ConfigurationDocument LoadOrQuarantine(out bool wasCorruptQuarantined, out string? quarantineMessage)
    {
        wasCorruptQuarantined = false;
        quarantineMessage = null;

        lock (_fileLock)
        {
            if (!File.Exists(_configFilePath))
            {
                return new ConfigurationDocument
                {
                    SchemaVersion = 2,
                    ConfigGeneration = 1,
                    UpdatedAtUtc = DateTimeOffset.UtcNow,
                    Registrations = new List<PrinterRegistration>()
                };
            }

            if (TryReadAndValidateFile(_configFilePath, out var validDoc, out string validationError) &&
                validDoc is not null)
            {
                return validDoc;
            }

            // In Dry-Run mode (DEV02-F-01), report the corrupt state in memory without renaming or touching the file on disk
            if (_isReadOnlyDryRun)
            {
                wasCorruptQuarantined = true;
                quarantineMessage = $"[DRY RUN] Corrupt configuration detected in '{Path.GetFileName(_configFilePath)}' (file not renamed in Dry-Run mode): {validationError}";
                return new ConfigurationDocument
                {
                    SchemaVersion = 2,
                    ConfigGeneration = 1,
                    UpdatedAtUtc = DateTimeOffset.UtcNow,
                    Registrations = new List<PrinterRegistration>()
                };
            }

            // Corrupt configuration quarantine: NEVER silently overwrite with an empty file
            string timestamp = DateTimeOffset.UtcNow.ToString("yyyyMMdd-HHmmss-fff");
            string quarantinePath = Path.Combine(_directoryPath, $"printers.corrupted.{timestamp}.json");

            try
            {
                File.Move(_configFilePath, quarantinePath, overwrite: true);
            }
            catch (Exception ex)
            {
                validationError += $" (Move to quarantine failed: {ex.Message})";
            }

            wasCorruptQuarantined = true;
            quarantineMessage = $"Corrupt configuration quarantined to '{Path.GetFileName(quarantinePath)}': {validationError}";

            return new ConfigurationDocument
            {
                SchemaVersion = 2,
                ConfigGeneration = 1,
                UpdatedAtUtc = DateTimeOffset.UtcNow,
                Registrations = new List<PrinterRegistration>()
            };
        }
    }

    public void SaveAtomically(ConfigurationDocument document)
    {
        if (document is null)
        {
            throw new ArgumentNullException(nameof(document));
        }

        lock (_fileLock)
        {
            if (!TryValidateDocument(document, out string preSaveError))
            {
                throw new InvalidOperationException($"Refusing to save invalid ConfigurationDocument: {preSaveError}");
            }

            // In Dry-Run mode (DEV02-F-01), never create directories or write .tmp, .bak, or printers.json to disk
            if (_isReadOnlyDryRun)
            {
                return;
            }

            Directory.CreateDirectory(_directoryPath);
            string json = JsonSerializer.Serialize(document, SerializerOptions);
            byte[] utf8Bytes = Encoding.UTF8.GetBytes(json);

            // Step 3: Write-Through & Flush to disk on printers.json.tmp
            using (var fs = new FileStream(
                       _tempFilePath,
                       FileMode.Create,
                       FileAccess.Write,
                       FileShare.None,
                       bufferSize: 4096,
                       FileOptions.WriteThrough))
            {
                fs.Write(utf8Bytes, 0, utf8Bytes.Length);
                fs.Flush(flushToDisk: true);
            }

            // Re-open and deserialize printers.json.tmp through the full validator
            if (!TryReadAndValidateFile(_tempFilePath, out _, out string readBackError))
            {
                throw new IOException($"Write-through read-back verification failed for '{_tempFilePath}': {readBackError}");
            }

            // Step 4: Backup existing valid printers.json -> printers.json.bak, then replace atomically
            if (File.Exists(_configFilePath))
            {
                if (TryReadAndValidateFile(_configFilePath, out _, out _))
                {
                    File.Copy(_configFilePath, _backupFilePath, overwrite: true);
                }
                File.Move(_tempFilePath, _configFilePath, overwrite: true);
            }
            else
            {
                File.Move(_tempFilePath, _configFilePath, overwrite: true);
            }
        }
    }

    /// <summary>
    /// Executes the 7-step backup restore validation protocol (Section 13.3, NEW-M-06, AC-15).
    /// Rejects and quarantines corrupt or duplicate-containing backups without overwriting active configuration.
    /// </summary>
    public (bool IsSuccess, ConfigurationDocument? RestoredDocument, string Message) RestoreFromBackup()
    {
        lock (_fileLock)
        {
            // Step 1: Verify printers.json.bak exists and is non-empty
            if (!File.Exists(_backupFilePath))
            {
                return (false, null, "Backup file 'printers.json.bak' does not exist.");
            }

            var fileInfo = new FileInfo(_backupFilePath);
            if (fileInfo.Length == 0)
            {
                string quarantined = QuarantineInvalidBackupLocked("Backup file 'printers.json.bak' is empty (0 bytes).");
                return (false, null, quarantined);
            }

            // Steps 2–5: Strict JSON parse, schemaVersion == 2 check, required fields, and 1-to-1-to-1 uniqueness
            if (!TryReadAndValidateFile(_backupFilePath, out var validatedBackup, out string validationError) ||
                validatedBackup is null)
            {
                // Step 6: Reject restore, preserve current printers.json, copy invalid backup to printers.bak.corrupted.<ts>.json
                string quarantinedMsg = QuarantineInvalidBackupLocked(validationError);
                return (false, null, quarantinedMsg);
            }

            // Step 7: Validated — return document so RoomRegistrationService can stamp ConfigGeneration and save via .tmp protocol
            return (true, validatedBackup, $"Restored {validatedBackup.Registrations.Count} verified room registration(s) from 'printers.json.bak'.");
        }
    }

    private string QuarantineInvalidBackupLocked(string reason)
    {
        if (_isReadOnlyDryRun)
        {
            return $"[DRY RUN] Backup restore rejected ({reason}). No quarantine file created in Dry-Run mode.";
        }

        string timestamp = DateTimeOffset.UtcNow.ToString("yyyyMMdd-HHmmss-fff");
        string corruptBakPath = Path.Combine(_directoryPath, $"printers.bak.corrupted.{timestamp}.json");
        try
        {
            File.Copy(_backupFilePath, corruptBakPath, overwrite: true);
        }
        catch
        {
            // Non-fatal if copy fails
        }

        return $"Backup restore rejected ({reason}). Invalid backup quarantined to '{Path.GetFileName(corruptBakPath)}'. Active configuration remains untouched.";
    }

    public static bool TryReadAndValidateFile(
        string filePath,
        out ConfigurationDocument? document,
        out string errorMessage)
    {
        document = null;
        errorMessage = string.Empty;

        try
        {
            string rawJson = File.ReadAllText(filePath, Encoding.UTF8);
            if (string.IsNullOrWhiteSpace(rawJson))
            {
                errorMessage = "File is empty or whitespace.";
                return false;
            }

            var parsed = JsonSerializer.Deserialize<ConfigurationDocument>(rawJson, SerializerOptions);
            if (parsed is null)
            {
                errorMessage = "JSON deserialized to null.";
                return false;
            }

            if (!TryValidateDocument(parsed, out errorMessage))
            {
                return false;
            }

            document = parsed;
            return true;
        }
        catch (JsonException jex)
        {
            errorMessage = $"Malformed JSON syntax: {jex.Message}";
            return false;
        }
        catch (Exception ex)
        {
            errorMessage = $"File read error: {ex.Message}";
            return false;
        }
    }

    public static bool TryValidateDocument(ConfigurationDocument doc, out string errorMessage)
    {
        errorMessage = string.Empty;

        if (doc.SchemaVersion != 2)
        {
            errorMessage = $"Unsupported schemaVersion '{doc.SchemaVersion}' (expected 2).";
            return false;
        }

        if (doc.Registrations is null)
        {
            errorMessage = "Registrations array is null.";
            return false;
        }

        var seenSerials = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var seenRooms = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var seenOwnedQueues = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var reg in doc.Registrations)
        {
            if (reg is null)
            {
                errorMessage = "Registration entry is null.";
                return false;
            }

            string rawSerial = reg.UsbSerial?.Trim() ?? string.Empty;
            if (!PhysicalRootCounter.TryValidateHardwareSerial(
                    PhysicalRootCounter.CanonG2010VidPidPrefix + rawSerial,
                    out _,
                    out string normalizedSerial,
                    out string serialErr))
            {
                errorMessage = $"Invalid usbSerial '{rawSerial}': {serialErr}";
                return false;
            }

            string room = reg.RoomName?.Trim() ?? string.Empty;
            if (string.IsNullOrWhiteSpace(room))
            {
                errorMessage = $"Registration for serial '{normalizedSerial}' has an empty roomName.";
                return false;
            }

            string ownedQueue = reg.OwnedQueueName?.Trim() ?? string.Empty;
            if (string.IsNullOrWhiteSpace(ownedQueue))
            {
                errorMessage = $"Registration for serial '{normalizedSerial}' has an empty ownedQueueName.";
                return false;
            }

            if (!Enum.IsDefined(typeof(VerificationStatus), reg.VerificationStatus))
            {
                errorMessage = $"Registration for serial '{normalizedSerial}' has invalid verificationStatus.";
                return false;
            }

            if (!seenSerials.Add(normalizedSerial))
            {
                errorMessage = $"Duplicate usbSerial '{normalizedSerial}' detected.";
                return false;
            }

            if (!seenRooms.Add(room))
            {
                errorMessage = $"Duplicate roomName '{room}' detected.";
                return false;
            }

            if (!seenOwnedQueues.Add(ownedQueue))
            {
                errorMessage = $"Duplicate ownedQueueName '{ownedQueue}' detected.";
                return false;
            }
        }

        return true;
    }
}
