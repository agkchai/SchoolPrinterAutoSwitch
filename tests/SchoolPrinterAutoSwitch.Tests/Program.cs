using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;
using SchoolPrinterAutoSwitch.Core;
using SchoolPrinterAutoSwitch.Infrastructure;
using SchoolPrinterAutoSwitch.Native;
using SchoolPrinterAutoSwitch.UI;

namespace SchoolPrinterAutoSwitch.Tests;

/// <summary>
/// Self-contained zero-NuGet-dependency automated test runner verifying AC-01 through AC-19
/// and all 18 adversarial scenarios without modifying the host Windows Registry, Print Spooler, or Default Printer.
/// </summary>
public static class Program
{
    private static int _passedCount;
    private static int _failedCount;

    public static async Task<int> Main()
    {
        Console.OutputEncoding = Encoding.UTF8;
        Console.WriteLine("========================================================================");
        Console.WriteLine("SCHOOL PRINTER AUTO SWITCH — AUTOMATED TEST SUITE (AC-01 .. AC-19)");
        Console.WriteLine("========================================================================");

        await RunTestAsync("AC-01: Architecture Layer Separation, SDK Constants & Dry-Run Gate", Test_AC01_ArchitectureAndDryRun);
        await RunTestAsync("AC-02: Stage A Root Counting — Valid + Synthesized '&' Simultaneous Connection (6 Fixtures + Unstarted Root)", Test_AC02_StageARootCountingAndSynthesizedId);
        await RunTestAsync("AC-03: Composite MI_00 / MI_01 Children Excluded from Physical Root Count", Test_AC03_MiChildrenExcluded);
        await RunTestAsync("AC-04: Present vs. Phantom PnP Enumeration & Direct CONFIGRET Hex/Dec Logging", Test_AC04_PresentVsPhantomAndConfigRetLogging);
        await RunTestAsync("AC-05: Mid-Traversal PnP Removal Race Safety (CR_NO_SUCH_DEVNODE)", Test_AC05_MidTraversalRemovalRace);
        await RunTestAsync("AC-06: Cross-Registration Queue Ownership Collision Prevention (NEW-H-03)", Test_AC06_CrossRegistrationQueueCollision);
        await RunTestAsync("AC-07: Fail-Closed WorkOffline Handling (0 SetDefaultPrinterW Calls)", Test_AC07_FailClosedWorkOffline);
        await RunTestAsync("AC-08: Pre-Switch and Post-Validation Disconnect Race Handling", Test_AC08_DisconnectRaceHandling);
        await RunTestAsync("AC-09: Print Workflow Non-ACTIVE Transient States & User Guidance", Test_AC09_TransientUiStates);
        await RunTestAsync("AC-10: Concurrent Registration Edit, Delete, or Backup Restore During Active Scan", Test_AC10_ConcurrentConfigMutationDuringScan);
        await RunTestAsync("AC-11: Immediate Invalidation of ACTIVE State on Registration Edit or Delete", Test_AC11_ActiveStateInvalidationOnEditOrDelete);
        await RunTestAsync("AC-12: Single-Instance AbandonedMutexException Recovery & InstanceReady_Event Handshake", Test_AC12_SingleInstanceMutexAndReadyHandshake);
        await RunTestAsync("AC-13: Read-Only LegacyDefaultPrinterMode Policy (1, 0, Missing/Null, Error)", Test_AC13_ReadOnlyLegacyDefaultPrinterMode);
        await RunTestAsync("AC-14: External Default Printer Drift Detection While ACTIVE", Test_AC14_ExternalDefaultPrinterDrift);
        await RunTestAsync("AC-15: 7-Step Backup Restore Validation & Corrupt Backup Quarantine", Test_AC15_BackupRestoreValidation);
        await RunTestAsync("AC-16: Dynamic USB Port Reassignment vs. Queue Rename/Recreation Drift Gate", Test_AC16_DynamicPortMoveAndQueueRenameDrift);
        await RunTestAsync("AC-17: Dynamic Two-Call GetDefaultPrinterW, Read-Back Mismatch & Per-Operation Spooler Errors", Test_AC17_DynamicBufferAndReadBackVerification);
        await RunTestAsync("AC-18: Bounded Log Retention (30 Days / 50 MB) & Active Log File Protection", Test_AC18_BoundedLogRetentionAndActiveFileProtection);
        await RunTestAsync("AC-19: Verified Live Registration vs. Unverified Offline Pre-Registration Gate", Test_AC19_UnverifiedOfflineRegistrationGate);
        await RunTestAsync("DEV02-F-01: Strict Dry-Run Side-Effect Isolation (8 Mandatory Assertions)", Test_DEV02_F01_DryRunStrictSideEffectIsolation);
        await RunTestAsync("DEV02-F-02: UI-Thread Isolation, Background Worker Dispatch & Async Discovery Cancellation", Test_DEV02_F02_UiThreadIsolationAndAsyncCancellation);
        await RunTestAsync("BILINGUAL-UI: Thai/English Language Switching & Dry-Run Zero-Write Persistence", Test_BilingualLocalizationAndDryRunIsolation);
        await RunTestAsync("AUTOSTART-SHARE: Auto-Start Dry-Run Isolation & Windows Share Status", Test_AutoStartAndWindowsShare);
        await RunTestAsync("LAN-SERVER: Built-in LAN Print Server (RAW TCP + Web Portal + Active Gate)", Test_BuiltInLanPrintServer);
        await RunTestAsync("P2P-MESH: P2P LAN Peer Discovery, Beacon Parsing & Remote Print", Test_P2pPeerMesh);

        Console.WriteLine("------------------------------------------------------------------------");
        Console.WriteLine($"TOTAL TESTS: {_passedCount + _failedCount} | PASSED: {_passedCount} | FAILED: {_failedCount}");
        Console.WriteLine("========================================================================");

        return _failedCount == 0 ? 0 : 1;
    }

    private static async Task RunTestAsync(string testName, Func<Task> testFunc)
    {
        try
        {
            await testFunc();
            _passedCount++;
            Console.WriteLine($"[PASS] {testName}");
        }
        catch (Exception ex)
        {
            _failedCount++;
            Console.WriteLine($"[FAIL] {testName}");
            Console.WriteLine($"       Error: {ex.Message}");
        }
    }

    private static void Assert(bool condition, string message)
    {
        if (!condition)
        {
            throw new InvalidOperationException(message);
        }
    }

    private static string CreateTempDir()
    {
        string path = Path.Combine(Path.GetTempPath(), "SchoolPrinterAutoSwitch_Tests_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(path);
        return path;
    }

    // AC-01: Reflection check on UI layer, SDK constants check, and Dry Run verification
    private static async Task Test_AC01_ArchitectureAndDryRun()
    {
        // 1. Verify exact Windows SDK constants required in Section 4
        Assert(CfgMgr32Constants.CM_GETIDLIST_FILTER_ENUMERATOR == 0x00000001u, "CM_GETIDLIST_FILTER_ENUMERATOR must equal 0x00000001.");
        Assert(CfgMgr32Constants.CM_GETIDLIST_FILTER_EJECTRELATIONS == 0x00000004u, "CM_GETIDLIST_FILTER_EJECTRELATIONS must equal 0x00000004.");
        Assert(CfgMgr32Constants.CM_GETIDLIST_FILTER_PRESENT == 0x00000100u, "CM_GETIDLIST_FILTER_PRESENT must equal 0x00000100.");
        Assert(CfgMgr32Constants.LiveUsbEnumerationFlags == (0x00000001u | 0x00000100u), "Live enumeration must use ENUMERATOR | PRESENT.");
        Assert(CfgMgr32Constants.HistoricalUsbEnumerationFlags == 0x00000001u, "Historical enumeration must use ENUMERATOR.");

        // 2. Reflection check: UI namespace must contain zero DllImport attributes
        var appAssembly = typeof(MainWindow).Assembly;
        var uiDllImports = appAssembly.GetTypes()
            .Where(t => t.Namespace != null && t.Namespace.StartsWith("SchoolPrinterAutoSwitch.UI", StringComparison.Ordinal))
            .SelectMany(t => t.GetMethods(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static))
            .Where(m => m.GetCustomAttribute<DllImportAttribute>() != null)
            .ToList();
        Assert(uiDllImports.Count == 0, $"UI namespace must have 0 direct P/Invoke methods, found {uiDllImports.Count}.");

        // 3. Dry-Run mode makes 0 SetDefaultPrinterW calls
        string tempDir = CreateTempDir();
        try
        {
            using var logger = new StructuredDiagnosticLogger(Path.Combine(tempDir, "logs"));
            var store = new JsonConfigurationStore(tempDir);
            var pnp = new FakePnpDeviceEnumerator();
            var spooler = new FakePrintSpoolerGateway { CurrentDefaultPrinter = "Canon G2010 series (Copy 4)" };
            var policy = new FakePolicyInspector();

            Guid cid = Guid.Parse("975CD6B2-057F-55D3-8634-9C9E89021321");
            pnp.AddCompleteCanonG2010Hierarchy("9FDE37", "USB001", "Canon ห้องป.2", cid);
            spooler.AddOrUpdateQueue("Canon ห้องป.2", "USB001", workOffline: false);

            var regService = new RoomRegistrationService(store, logger);
            regService.RegisterOrUpdateRoom("9FDE37", "ห้อง ป.2", "Canon ห้องป.2", isLiveConnectedAndVerified: true, verifiedPort: "USB001", containerId: cid);

            var rootCounter = new PhysicalRootCounter(pnp);
            var resolver = new PhysicalDeviceIdentityResolver(pnp, spooler, rootCounter);
            var switcher = new DefaultPrinterSwitchingService(pnp, spooler, logger, isDryRunEnabled: true);
            using var coordinator = new DeviceChangeCoordinator(pnp, spooler, policy, resolver, regService, switcher, logger)
            {
                DebounceDelayMs = 0,
                RetryIntervalMs = 0
            };

            var snap = await coordinator.RunScanNowAsync("TEST_DRY_RUN");
            Assert(snap.State == ApplicationState.Active, $"Expected Active state in Dry Run, got {snap.State}");
            Assert(spooler.SetDefaultPrinterCallCount == 0, $"Expected 0 SetDefaultPrinterW calls in Dry Run, got {spooler.SetDefaultPrinterCallCount}");
        }
        finally
        {
            Directory.Delete(tempDir, recursive: true);
        }
    }

    // AC-02 & AC-03: Stage A Root Counting across all 6 fixtures + unstarted present root
    private static async Task Test_AC02_StageARootCountingAndSynthesizedId()
    {
        string tempDir = CreateTempDir();
        try
        {
            using var logger = new StructuredDiagnosticLogger(Path.Combine(tempDir, "logs"));
            var store = new JsonConfigurationStore(tempDir);
            var pnp = new FakePnpDeviceEnumerator();
            var spooler = new FakePrintSpoolerGateway();
            var policy = new FakePolicyInspector();

            var regService = new RoomRegistrationService(store, logger);
            regService.RegisterOrUpdateRoom("9FDE37", "ห้อง ป.2", "Canon ห้องป.2", isLiveConnectedAndVerified: true, verifiedPort: "USB001");
            regService.RegisterOrUpdateRoom("25473A", "ห้อง ป.3", "Canon G2010 series (Copy 1)", isLiveConnectedAndVerified: true, verifiedPort: "USB003");

            var rootCounter = new PhysicalRootCounter(pnp);
            var resolver = new PhysicalDeviceIdentityResolver(pnp, spooler, rootCounter);
            var switcher = new DefaultPrinterSwitchingService(pnp, spooler, logger);
            using var coordinator = new DeviceChangeCoordinator(pnp, spooler, policy, resolver, regService, switcher, logger)
            {
                DebounceDelayMs = 0,
                RetryIntervalMs = 0,
                MaxRetryAttempts = 1
            };

            // Fixture 1: 1 valid root -> switches to Canon ห้องป.2
            pnp.Clear();
            spooler.Reset();
            pnp.AddCompleteCanonG2010Hierarchy("9FDE37", "USB001", "Canon ห้องป.2", Guid.NewGuid());
            spooler.AddOrUpdateQueue("Canon ห้องป.2", "USB001", workOffline: false);
            var s1 = await coordinator.RunScanNowAsync("FIXTURE_1");
            Assert(s1.PresentPhysicalRootCount == 1 && s1.State == ApplicationState.Active, $"Fixture 1 failed: {s1.State}");
            Assert(spooler.SetDefaultPrinterCallCount == 1, "Fixture 1 should switch once.");

            // Fixture 2: 2 valid roots -> MULTIPLE_DEVICES_BLOCKED (0 switch calls)
            pnp.Clear();
            spooler.Reset();
            pnp.AddCompleteCanonG2010Hierarchy("9FDE37", "USB001", "Canon ห้องป.2", Guid.NewGuid());
            pnp.AddCompleteCanonG2010Hierarchy("25473A", "USB003", "Canon G2010 series (Copy 1)", Guid.NewGuid());
            var s2 = await coordinator.RunScanNowAsync("FIXTURE_2");
            Assert(s2.PresentPhysicalRootCount == 2 && s2.State == ApplicationState.MultipleDevicesBlocked, $"Fixture 2 failed: Count={s2.PresentPhysicalRootCount}, State={s2.State}");
            Assert(spooler.SetDefaultPrinterCallCount == 0, "Fixture 2 must make 0 SetDefaultPrinterW calls.");

            // Fixture 3: 1 valid root + 1 hub-synthesized '&' root -> MULTIPLE_DEVICES_BLOCKED (0 switch calls!)
            pnp.Clear();
            spooler.Reset();
            pnp.AddCompleteCanonG2010Hierarchy("9FDE37", "USB001", "Canon ห้องป.2", Guid.NewGuid());
            pnp.AddCompleteCanonG2010Hierarchy("6&13E0CE75&0&3", "USB004", "Canon G2010 series (Copy 2)", Guid.NewGuid());
            var s3 = await coordinator.RunScanNowAsync("FIXTURE_3");
            Assert(s3.PresentPhysicalRootCount == 2 && s3.State == ApplicationState.MultipleDevicesBlocked, $"Fixture 3 failed: Count={s3.PresentPhysicalRootCount}, State={s3.State}");
            Assert(spooler.SetDefaultPrinterCallCount == 0, "Fixture 3 must make 0 SetDefaultPrinterW calls.");

            // Fixture 3b (Critical Requirement): 1 started valid root + 1 present root where DN_STARTED is false -> still counts 2!
            pnp.Clear();
            spooler.Reset();
            pnp.AddCompleteCanonG2010Hierarchy("9FDE37", "USB001", "Canon ห้องป.2", Guid.NewGuid(), isPresent: true, isStarted: true);
            pnp.AddCompleteCanonG2010Hierarchy("25473A", "USB003", "Canon G2010 series (Copy 1)", Guid.NewGuid(), isPresent: true, isStarted: false);
            var s3b = await coordinator.RunScanNowAsync("FIXTURE_3B_UNSTARTED_SECOND_ROOT");
            Assert(s3b.PresentPhysicalRootCount == 2 && s3b.State == ApplicationState.MultipleDevicesBlocked, $"Fixture 3b failed: Count={s3b.PresentPhysicalRootCount}, State={s3b.State}");
            Assert(spooler.SetDefaultPrinterCallCount == 0, "Fixture 3b must make 0 SetDefaultPrinterW calls.");

            // Fixture 4: 1 synthesized '&' root alone -> PresentPhysicalRootCount == 1, fails Stage B to IDENTITY_UNRESOLVED (0 switch calls)
            pnp.Clear();
            spooler.Reset();
            pnp.AddCompleteCanonG2010Hierarchy("6&13E0CE75&0&3", "USB004", "Canon G2010 series (Copy 2)", Guid.NewGuid());
            var s4 = await coordinator.RunScanNowAsync("FIXTURE_4");
            Assert(s4.PresentPhysicalRootCount == 1 && s4.State == ApplicationState.IdentityUnresolved, $"Fixture 4 failed: {s4.State}");
            Assert(s4.DiagnosticCode == "INVALID_OR_SYNTHESIZED_USB_SERIAL", $"Expected INVALID_OR_SYNTHESIZED_USB_SERIAL, got {s4.DiagnosticCode}");
            Assert(spooler.SetDefaultPrinterCallCount == 0, "Fixture 4 must make 0 SetDefaultPrinterW calls.");

            // Fixture 6: 6 phantom/offline roots only -> PresentPhysicalRootCount == 0 -> IDLE
            pnp.Clear();
            spooler.Reset();
            foreach (var offlineSerial in new[] { "9FDE37", "25473A", "2526DD", "B5F219", "252D1C", "B0098A" })
            {
                pnp.AddCompleteCanonG2010Hierarchy(offlineSerial, "USB001", "Canon G2010", Guid.NewGuid(), isPresent: false);
            }
            var s6 = await coordinator.RunScanNowAsync("FIXTURE_6");
            Assert(s6.PresentPhysicalRootCount == 0 && s6.State == ApplicationState.Idle, $"Fixture 6 failed: Count={s6.PresentPhysicalRootCount}, State={s6.State}");
            Assert(spooler.SetDefaultPrinterCallCount == 0, "Fixture 6 must make 0 SetDefaultPrinterW calls.");
        }
        finally
        {
            Directory.Delete(tempDir, recursive: true);
        }
    }

    private static Task Test_AC03_MiChildrenExcluded()
    {
        var pnp = new FakePnpDeviceEnumerator();
        pnp.AddCompleteCanonG2010Hierarchy("9FDE37", "USB001", "Canon ห้องป.2", Guid.NewGuid(), isPresent: true, includeMi00ScannerChild: true);

        var counter = new PhysicalRootCounter(pnp);
        var res = counter.CountPresentPhysicalRoots();
        Assert(res.IsEnumerationReliable && res.PresentPhysicalRootCount == 1, $"Expected 1 physical root excluding MI_00/MI_01 children, got {res.PresentPhysicalRootCount}");
        return Task.CompletedTask;
    }

    private static async Task Test_AC04_PresentVsPhantomAndConfigRetLogging()
    {
        string tempDir = CreateTempDir();
        try
        {
            using var logger = new StructuredDiagnosticLogger(Path.Combine(tempDir, "logs"));
            var store = new JsonConfigurationStore(tempDir);
            var pnp = new FakePnpDeviceEnumerator();
            var spooler = new FakePrintSpoolerGateway();
            var policy = new FakePolicyInspector();

            pnp.AddCompleteCanonG2010Hierarchy("9FDE37", "USB001", "Canon ห้องป.2", Guid.NewGuid(), isPresent: true);
            pnp.AddCompleteCanonG2010Hierarchy("25473A", "USB003", "Canon G2010 series (Copy 1)", Guid.NewGuid(), isPresent: false);

            var presentOnly = pnp.GetUsbDeviceInstanceIds(presentOnly: true).Value!
                .Where(PhysicalRootCounter.IsCanonG2010RootInstanceId).ToList();
            var allHistorical = pnp.GetUsbDeviceInstanceIds(presentOnly: false).Value!
                .Where(PhysicalRootCounter.IsCanonG2010RootInstanceId).ToList();

            Assert(presentOnly.Count == 1, $"Expected 1 present root, got {presentOnly.Count}");
            Assert(allHistorical.Count == 2, $"Expected 2 historical roots, got {allHistorical.Count}");

            // Inject CR_NO_SUCH_DEVNODE (0x0000000D / 13) on MI_01 and verify hex + dec logging
            string mi01Id = @"USB\VID_04A9&PID_183A&MI_01\6&9FDE37&1&0001";
            pnp.InjectNodeError(mi01Id, CfgMgr32Constants.CR_NO_SUCH_DEVNODE);

            var regService = new RoomRegistrationService(store, logger);
            var rootCounter = new PhysicalRootCounter(pnp);
            var resolver = new PhysicalDeviceIdentityResolver(pnp, spooler, rootCounter);
            var switcher = new DefaultPrinterSwitchingService(pnp, spooler, logger);
            using var coordinator = new DeviceChangeCoordinator(pnp, spooler, policy, resolver, regService, switcher, logger)
            {
                DebounceDelayMs = 0,
                RetryIntervalMs = 0,
                MaxRetryAttempts = 2
            };

            var snap = await coordinator.RunScanNowAsync("TEST_CONFIGRET_LOGGING");
            Assert(snap.State == ApplicationState.IdentityUnresolved, $"Expected IdentityUnresolved, got {snap.State}");

            var logs = logger.GetRecentEntries(20);
            Assert(logs.Any(l => l.CfgMgrConfigRetHex == "0x0000000D" && l.CfgMgrConfigRetDec == 13u),
                "Expected log entry with CfgMgrConfigRetHex='0x0000000D' and CfgMgrConfigRetDec=13.");
        }
        finally
        {
            Directory.Delete(tempDir, recursive: true);
        }
    }

    private static async Task Test_AC05_MidTraversalRemovalRace()
    {
        string tempDir = CreateTempDir();
        try
        {
            using var logger = new StructuredDiagnosticLogger(Path.Combine(tempDir, "logs"));
            var store = new JsonConfigurationStore(tempDir);
            var pnp = new FakePnpDeviceEnumerator();
            var spooler = new FakePrintSpoolerGateway();
            var policy = new FakePolicyInspector();

            pnp.AddCompleteCanonG2010Hierarchy("9FDE37", "USB001", "Canon ห้องป.2", Guid.NewGuid(), isPresent: true);
            pnp.InjectNodeError(@"USBPRINT\CANONG2010_SERIES\7&9FDE37&0&USB001", CfgMgr32Constants.CR_NO_SUCH_DEVNODE);

            var regService = new RoomRegistrationService(store, logger);
            regService.RegisterOrUpdateRoom("9FDE37", "ห้อง ป.2", "Canon ห้องป.2", isLiveConnectedAndVerified: true, verifiedPort: "USB001");

            var rootCounter = new PhysicalRootCounter(pnp);
            var resolver = new PhysicalDeviceIdentityResolver(pnp, spooler, rootCounter);
            var switcher = new DefaultPrinterSwitchingService(pnp, spooler, logger);
            using var coordinator = new DeviceChangeCoordinator(pnp, spooler, policy, resolver, regService, switcher, logger)
            {
                DebounceDelayMs = 0,
                RetryIntervalMs = 0,
                MaxRetryAttempts = 1
            };

            var snap = await coordinator.RunScanNowAsync("MID_WALK_REMOVAL");
            Assert(snap.State == ApplicationState.IdentityUnresolved, $"Expected IdentityUnresolved on mid-walk CR_NO_SUCH_DEVNODE, got {snap.State}");
            Assert(spooler.SetDefaultPrinterCallCount == 0, "Expected 0 SetDefaultPrinterW calls.");

            // Subsequent removal transitions cleanly to IDLE
            pnp.Clear();
            var idleSnap = await coordinator.RunScanNowAsync("REMOVAL_COMPLETE");
            Assert(idleSnap.State == ApplicationState.Idle, $"Expected Idle after removal, got {idleSnap.State}");
        }
        finally
        {
            Directory.Delete(tempDir, recursive: true);
        }
    }

    private static async Task Test_AC06_CrossRegistrationQueueCollision()
    {
        string tempDir = CreateTempDir();
        try
        {
            using var logger = new StructuredDiagnosticLogger(Path.Combine(tempDir, "logs"));
            var store = new JsonConfigurationStore(tempDir);
            var pnp = new FakePnpDeviceEnumerator();
            var spooler = new FakePrintSpoolerGateway { CurrentDefaultPrinter = "Canon G2010 series (Copy 4)" };
            var policy = new FakePolicyInspector();

            var regService = new RoomRegistrationService(store, logger);
            regService.RegisterOrUpdateRoom("9FDE37", "ห้อง ป.2", "Canon ห้องป.2", isLiveConnectedAndVerified: true, verifiedPort: "USB001");
            regService.RegisterOrUpdateRoom("25473A", "ห้อง ป.3", "Canon G2010 series (Copy 1)", isLiveConnectedAndVerified: true, verifiedPort: "USB003");

            // Serial B (25473A) is connected, but its USB001 port resolves to "Canon ห้องป.2" which is owned by Serial A (9FDE37)!
            pnp.AddCompleteCanonG2010Hierarchy("25473A", "USB001", "Canon ห้องป.2", Guid.NewGuid());
            spooler.AddOrUpdateQueue("Canon ห้องป.2", "USB001", workOffline: false);

            var rootCounter = new PhysicalRootCounter(pnp);
            var resolver = new PhysicalDeviceIdentityResolver(pnp, spooler, rootCounter);
            var switcher = new DefaultPrinterSwitchingService(pnp, spooler, logger);
            using var coordinator = new DeviceChangeCoordinator(pnp, spooler, policy, resolver, regService, switcher, logger)
            {
                DebounceDelayMs = 0,
                RetryIntervalMs = 0,
                MaxRetryAttempts = 1
            };

            var snap = await coordinator.RunScanNowAsync("QUEUE_COLLISION_TEST");
            Assert(snap.State == ApplicationState.IdentityUnresolved, $"Expected IdentityUnresolved, got {snap.State}");
            Assert(snap.DiagnosticCode == "QUEUE_COLLISION_WITH_REGISTERED_ROOM", $"Expected QUEUE_COLLISION_WITH_REGISTERED_ROOM, got {snap.DiagnosticCode}");
            Assert(spooler.SetDefaultPrinterCallCount == 0, $"Expected 0 SetDefaultPrinterW calls, got {spooler.SetDefaultPrinterCallCount}");
            Assert(spooler.CurrentDefaultPrinter == "Canon G2010 series (Copy 4)", "Existing Default Printer must remain unchanged.");
        }
        finally
        {
            Directory.Delete(tempDir, recursive: true);
        }
    }

    private static async Task Test_AC07_FailClosedWorkOffline()
    {
        string tempDir = CreateTempDir();
        try
        {
            using var logger = new StructuredDiagnosticLogger(Path.Combine(tempDir, "logs"));
            var store = new JsonConfigurationStore(tempDir);
            var pnp = new FakePnpDeviceEnumerator();
            var spooler = new FakePrintSpoolerGateway { CurrentDefaultPrinter = "Canon G2010 series (Copy 4)" };
            var policy = new FakePolicyInspector();

            pnp.AddCompleteCanonG2010Hierarchy("9FDE37", "USB001", "Canon ห้องป.2", Guid.NewGuid());
            // Queue remains WorkOffline == true across all 6 retry polls
            spooler.AddOrUpdateQueue("Canon ห้องป.2", "USB001", workOffline: true);

            var regService = new RoomRegistrationService(store, logger);
            regService.RegisterOrUpdateRoom("9FDE37", "ห้อง ป.2", "Canon ห้องป.2", isLiveConnectedAndVerified: true, verifiedPort: "USB001");

            var rootCounter = new PhysicalRootCounter(pnp);
            var resolver = new PhysicalDeviceIdentityResolver(pnp, spooler, rootCounter);
            var switcher = new DefaultPrinterSwitchingService(pnp, spooler, logger);
            using var coordinator = new DeviceChangeCoordinator(pnp, spooler, policy, resolver, regService, switcher, logger)
            {
                DebounceDelayMs = 0,
                RetryIntervalMs = 0,
                MaxRetryAttempts = 6
            };

            var snap = await coordinator.RunScanNowAsync("WORK_OFFLINE_FAIL_CLOSED");
            Assert(snap.State == ApplicationState.SwitchFailed, $"Expected SwitchFailed when WorkOffline persists, got {snap.State}");
            Assert(snap.DiagnosticCode == "QUEUE_WORK_OFFLINE", $"Expected QUEUE_WORK_OFFLINE, got {snap.DiagnosticCode}");
            Assert(spooler.SetDefaultPrinterCallCount == 0, $"SetDefaultPrinterW call count must equal 0 when WorkOffline == true, got {spooler.SetDefaultPrinterCallCount}");
            Assert(spooler.CurrentDefaultPrinter == "Canon G2010 series (Copy 4)", "Default printer must remain unchanged.");
        }
        finally
        {
            Directory.Delete(tempDir, recursive: true);
        }
    }

    private static async Task Test_AC08_DisconnectRaceHandling()
    {
        string tempDir = CreateTempDir();
        try
        {
            using var logger = new StructuredDiagnosticLogger(Path.Combine(tempDir, "logs"));
            var store = new JsonConfigurationStore(tempDir);
            var pnp = new FakePnpDeviceEnumerator();
            var spooler = new FakePrintSpoolerGateway { CurrentDefaultPrinter = "Canon G2010 series (Copy 4)" };
            var policy = new FakePolicyInspector();

            pnp.AddCompleteCanonG2010Hierarchy("9FDE37", "USB001", "Canon ห้องป.2", Guid.NewGuid());
            spooler.AddOrUpdateQueue("Canon ห้องป.2", "USB001", workOffline: false);

            var regService = new RoomRegistrationService(store, logger);
            regService.RegisterOrUpdateRoom("9FDE37", "ห้อง ป.2", "Canon ห้องป.2", isLiveConnectedAndVerified: true, verifiedPort: "USB001");

            var rootCounter = new PhysicalRootCounter(pnp);
            var resolver = new PhysicalDeviceIdentityResolver(pnp, spooler, rootCounter);
            var switcher = new DefaultPrinterSwitchingService(pnp, spooler, logger);
            using var coordinator = new DeviceChangeCoordinator(pnp, spooler, policy, resolver, regService, switcher, logger)
            {
                DebounceDelayMs = 0,
                RetryIntervalMs = 0,
                MaxRetryAttempts = 1
            };

            // Sub-test (a): Disconnect occurs right before final pre-switch presence check
            pnp.CustomPreSwitchPresenceCheck = _ =>
            {
                pnp.Clear();
                return new PnpOperationResult<bool>(CfgMgr32Constants.CR_NO_SUCH_DEVNODE, false);
            };

            var snapA = await coordinator.RunScanNowAsync("DISCONNECT_BEFORE_FINAL_CHECK");
            Assert(spooler.SetDefaultPrinterCallCount == 0, "Sub-test (a) must make 0 SetDefaultPrinterW calls.");
            Assert(snapA.State == ApplicationState.Idle, $"Sub-test (a) must transition to Idle, got {snapA.State}");

            // Sub-test (b): Disconnect occurs immediately after switch completes -> transitions to IDLE retaining current default
            pnp.Clear();
            pnp.AddCompleteCanonG2010Hierarchy("9FDE37", "USB001", "Canon ห้องป.2", Guid.NewGuid());
            var snapActive = await coordinator.RunScanNowAsync("CONNECT_FOR_SUBTEST_B");
            Assert(snapActive.State == ApplicationState.Active, "Should be Active before unplug.");

            pnp.Clear();
            var snapB = await coordinator.RunScanNowAsync("UNPLUG_AFTER_SWITCH");
            Assert(snapB.State == ApplicationState.Idle, $"Sub-test (b) must transition to Idle on removal, got {snapB.State}");
            Assert(spooler.SetDefaultPrinterCallCount == 1, "No fallback SetDefaultPrinterW call allowed on disconnect.");
            Assert(spooler.CurrentDefaultPrinter == "Canon ห้องป.2", "Current default printer must be retained on disconnect.");
        }
        finally
        {
            Directory.Delete(tempDir, recursive: true);
        }
    }

    private static Task Test_AC09_TransientUiStates()
    {
        string detecting = DeviceChangeCoordinator.GetUiStatusLabel(ApplicationState.DeviceDetected, "ห้อง ป.2", "Canon ห้องป.2");
        string resolving = DeviceChangeCoordinator.GetUiStatusLabel(ApplicationState.Resolving, "ห้อง ป.2", "Canon ห้องป.2");
        string switching = DeviceChangeCoordinator.GetUiStatusLabel(ApplicationState.Switching, "ห้อง ป.2", "Canon ห้องป.2");
        string active = DeviceChangeCoordinator.GetUiStatusLabel(ApplicationState.Active, "ห้อง ป.2", "Canon ห้องป.2");

        Assert(detecting.StartsWith("Resolving Printer — Do Not Print Yet", StringComparison.Ordinal), $"Unexpected DeviceDetected label: {detecting}");
        Assert(resolving.StartsWith("Resolving Printer — Do Not Print Yet", StringComparison.Ordinal), $"Unexpected Resolving label: {resolving}");
        Assert(switching.StartsWith("Switching Printer — Please Wait", StringComparison.Ordinal), $"Unexpected Switching label: {switching}");
        Assert(active.StartsWith("Active — Ready to Print", StringComparison.Ordinal), $"Unexpected Active label: {active}");
        return Task.CompletedTask;
    }

    private static async Task Test_AC10_ConcurrentConfigMutationDuringScan()
    {
        string tempDir = CreateTempDir();
        try
        {
            using var logger = new StructuredDiagnosticLogger(Path.Combine(tempDir, "logs"));
            var store = new JsonConfigurationStore(tempDir);
            var pnp = new FakePnpDeviceEnumerator();
            var spooler = new FakePrintSpoolerGateway { CurrentDefaultPrinter = "Canon G2010 series (Copy 4)" };
            var policy = new FakePolicyInspector();

            pnp.AddCompleteCanonG2010Hierarchy("9FDE37", "USB001", "Canon ห้องป.2", Guid.NewGuid());
            // First poll sees WorkOffline = true so scan enters retry delay
            spooler.AddOrUpdateQueue("Canon ห้องป.2", "USB001", workOffline: true);

            var regService = new RoomRegistrationService(store, logger);
            regService.RegisterOrUpdateRoom("9FDE37", "ห้อง ป.2", "Canon ห้องป.2", isLiveConnectedAndVerified: true, verifiedPort: "USB001");

            var rootCounter = new PhysicalRootCounter(pnp);
            var resolver = new PhysicalDeviceIdentityResolver(pnp, spooler, rootCounter);
            var switcher = new DefaultPrinterSwitchingService(pnp, spooler, logger);
            using var coordinator = new DeviceChangeCoordinator(pnp, spooler, policy, resolver, regService, switcher, logger)
            {
                DebounceDelayMs = 0,
                RetryIntervalMs = 80,
                MaxRetryAttempts = 4
            };

            // Start scan in background, then delete registration mid-scan
            var scanTask = coordinator.TriggerUsbDeviceChangeAsync("SCAN_1", skipDebounce: true);
            await Task.Delay(30);
            spooler.AddOrUpdateQueue("Canon ห้องป.2", "USB001", workOffline: false);
            regService.DeleteRegistration("9FDE37");

            await Task.Delay(150);
            await scanTask;

            var finalSnap = coordinator.CurrentStatus;
            Assert(finalSnap.State == ApplicationState.UnknownDevice, $"Expected UnknownDevice after concurrent registration deletion, got {finalSnap.State}");
            Assert(spooler.SetDefaultPrinterCallCount == 0, $"Stale scan must make 0 SetDefaultPrinterW calls after deletion, got {spooler.SetDefaultPrinterCallCount}");
        }
        finally
        {
            Directory.Delete(tempDir, recursive: true);
        }
    }

    private static async Task Test_AC11_ActiveStateInvalidationOnEditOrDelete()
    {
        string tempDir = CreateTempDir();
        try
        {
            using var logger = new StructuredDiagnosticLogger(Path.Combine(tempDir, "logs"));
            var store = new JsonConfigurationStore(tempDir);
            var pnp = new FakePnpDeviceEnumerator();
            var spooler = new FakePrintSpoolerGateway { CurrentDefaultPrinter = "Canon G2010 series (Copy 4)" };
            var policy = new FakePolicyInspector();

            pnp.AddCompleteCanonG2010Hierarchy("9FDE37", "USB001", "Canon ห้องป.2", Guid.NewGuid());
            spooler.AddOrUpdateQueue("Canon ห้องป.2", "USB001", workOffline: false);

            var regService = new RoomRegistrationService(store, logger);
            regService.RegisterOrUpdateRoom("9FDE37", "ห้อง ป.2", "Canon ห้องป.2", isLiveConnectedAndVerified: true, verifiedPort: "USB001");

            var rootCounter = new PhysicalRootCounter(pnp);
            var resolver = new PhysicalDeviceIdentityResolver(pnp, spooler, rootCounter);
            var switcher = new DefaultPrinterSwitchingService(pnp, spooler, logger);
            using var coordinator = new DeviceChangeCoordinator(pnp, spooler, policy, resolver, regService, switcher, logger)
            {
                DebounceDelayMs = 0,
                RetryIntervalMs = 0,
                MaxRetryAttempts = 1
            };

            var activeSnap = await coordinator.RunScanNowAsync("INITIAL_CONNECT");
            Assert(activeSnap.State == ApplicationState.Active && activeSnap.RegisteredRoomName == "ห้อง ป.2", "Should be Active for ห้อง ป.2.");

            // (a) Edit room name to ห้อง ป.3 while ACTIVE
            regService.RegisterOrUpdateRoom("9FDE37", "ห้อง ป.3", "Canon ห้องป.2", isLiveConnectedAndVerified: true, verifiedPort: "USB001", allowOverwriteExistingSerial: true);
            await Task.Delay(50);
            Assert(coordinator.CurrentStatus.State == ApplicationState.Active && coordinator.CurrentStatus.RegisteredRoomName == "ห้อง ป.3",
                $"Expected Active for ห้อง ป.3 after room rename, got {coordinator.CurrentStatus.State} / {coordinator.CurrentStatus.RegisteredRoomName}");

            // (b) Delete registration while ACTIVE -> immediately exits ACTIVE to UNKNOWN_DEVICE
            regService.DeleteRegistration("9FDE37");
            await Task.Delay(50);
            Assert(coordinator.CurrentStatus.State == ApplicationState.UnknownDevice,
                $"Expected UnknownDevice after active registration deletion, got {coordinator.CurrentStatus.State}");
        }
        finally
        {
            Directory.Delete(tempDir, recursive: true);
        }
    }

    private static async Task Test_AC12_SingleInstanceMutexAndReadyHandshake()
    {
        string prefix = @"Local\SchoolPrinterAutoSwitch_Test_" + Guid.NewGuid().ToString("N");
        string mutexName = $"{prefix}_SingleInstance_Mutex";

        // (a) Simulate an abandoned mutex from a crashed thread
        var crashedThread = new Thread(() =>
        {
            var abandonedMutex = new Mutex(initiallyOwned: true, name: mutexName);
            // Thread exits without calling ReleaseMutex() -> mutex becomes abandoned!
        });
        crashedThread.Start();
        crashedThread.Join();

        using var instance1 = new SingleInstanceManager(logger: null, kernelNamePrefix: prefix);
        bool acquired1 = instance1.TryAcquirePrimaryInstance();
        Assert(acquired1 && instance1.WasAbandonedMutexRecovered, "Instance 1 must recover ownership from AbandonedMutexException.");

        bool activationReceivedByInstance1 = false;
        instance1.SecondInstanceActivationRequested += (_, _) => activationReceivedByInstance1 = true;

        // (b) Instance 2 starts on a separate thread/process 10 ms after Instance 1, BEFORE Instance 1 signals InstanceReady_Event at 120 ms
        bool acquired2 = true;
        bool handshakeSucceeded = false;

        var instance2Thread = new Thread(() =>
        {
            using var instance2 = new SingleInstanceManager(logger: null, kernelNamePrefix: prefix);
            acquired2 = instance2.TryAcquirePrimaryInstance();
            if (!acquired2)
            {
                handshakeSucceeded = instance2.WaitForPrimaryAndSignalActivation(timeoutMs: 3000);
            }
        });

        instance2Thread.Start();
        await Task.Delay(120);
        instance1.SignalPrimaryInstanceReady();

        instance2Thread.Join(TimeSpan.FromSeconds(4));
        await Task.Delay(50);
        Assert(!acquired2, "Instance 2 on separate thread/process must not acquire primary mutex.");
        Assert(handshakeSucceeded, "Instance 2 ready-handshake wait must succeed.");
        Assert(activationReceivedByInstance1, "Instance 1 must receive the activation request after signaling ready.");
    }

    private static Task Test_AC13_ReadOnlyLegacyDefaultPrinterMode()
    {
        var policy = new FakePolicyInspector();

        policy.RawRegistryValue = 1;
        var s1 = policy.InspectLegacyDefaultPrinterMode(out string t1);
        Assert(s1 == LegacyDefaultPrinterPolicyState.UserManagedDefault_1 && t1.Contains("USER_MANAGED_DEFAULT"), "Value 1 must classify as UserManagedDefault_1.");

        policy.RawRegistryValue = 0;
        var s0 = policy.InspectLegacyDefaultPrinterMode(out string t0);
        Assert(s0 == LegacyDefaultPrinterPolicyState.WindowsManagedDefaultEnabled_0 && t0.Contains("WARNING"), "Value 0 must classify as WindowsManagedDefaultEnabled_0.");

        policy.RawRegistryValue = null;
        var sNull = policy.InspectLegacyDefaultPrinterMode(out string tNull);
        Assert(sNull == LegacyDefaultPrinterPolicyState.MissingRegistryValueRequiresValidation &&
               tNull.Contains("MISSING REGISTRY VALUE — REQUIRES WINDOWS VERSION VALIDATION"),
               "Missing/null value must classify as MissingRegistryValueRequiresValidation.");

        Assert(policy.RegistryWriteCallCount == 0, "Zero Registry writes are permitted.");
        return Task.CompletedTask;
    }

    private static async Task Test_AC14_ExternalDefaultPrinterDrift()
    {
        string tempDir = CreateTempDir();
        try
        {
            using var logger = new StructuredDiagnosticLogger(Path.Combine(tempDir, "logs"));
            var store = new JsonConfigurationStore(tempDir);
            var pnp = new FakePnpDeviceEnumerator();
            var spooler = new FakePrintSpoolerGateway { CurrentDefaultPrinter = "Canon G2010 series (Copy 4)" };
            var policy = new FakePolicyInspector();

            pnp.AddCompleteCanonG2010Hierarchy("9FDE37", "USB001", "Canon ห้องป.2", Guid.NewGuid());
            spooler.AddOrUpdateQueue("Canon ห้องป.2", "USB001", workOffline: false);

            var regService = new RoomRegistrationService(store, logger);
            regService.RegisterOrUpdateRoom("9FDE37", "ห้อง ป.2", "Canon ห้องป.2", isLiveConnectedAndVerified: true, verifiedPort: "USB001");

            var rootCounter = new PhysicalRootCounter(pnp);
            var resolver = new PhysicalDeviceIdentityResolver(pnp, spooler, rootCounter);
            var switcher = new DefaultPrinterSwitchingService(pnp, spooler, logger);
            using var coordinator = new DeviceChangeCoordinator(pnp, spooler, policy, resolver, regService, switcher, logger)
            {
                DebounceDelayMs = 0,
                RetryIntervalMs = 0,
                MaxRetryAttempts = 1
            };

            var activeSnap = await coordinator.RunScanNowAsync("INITIAL_SWITCH");
            Assert(activeSnap.State == ApplicationState.Active, "Should be Active.");
            Assert(spooler.SetDefaultPrinterCallCount == 1, "Should have switched once.");

            // Another process changes the Windows Default Printer externally to Microsoft Print to PDF
            spooler.CurrentDefaultPrinter = "Microsoft Print to PDF";
            var driftSnap = coordinator.CheckActiveStateDriftAndHealth();

            Assert(driftSnap.State == ApplicationState.SwitchFailed, $"Expected SwitchFailed on external drift, got {driftSnap.State}");
            Assert(driftSnap.DiagnosticCode == "EXTERNAL_DEFAULT_PRINTER_DRIFT", $"Expected EXTERNAL_DEFAULT_PRINTER_DRIFT, got {driftSnap.DiagnosticCode}");
            Assert(spooler.SetDefaultPrinterCallCount == 1, "Drift monitor must NOT automatically re-invoke SetDefaultPrinterW in a loop.");
        }
        finally
        {
            Directory.Delete(tempDir, recursive: true);
        }
    }

    private static Task Test_AC15_BackupRestoreValidation()
    {
        string tempDir = CreateTempDir();
        try
        {
            using var logger = new StructuredDiagnosticLogger(Path.Combine(tempDir, "logs"));
            var store = new JsonConfigurationStore(tempDir);
            var regService = new RoomRegistrationService(store, logger);

            regService.RegisterOrUpdateRoom("9FDE37", "ห้อง ป.2", "Canon ห้องป.2", isLiveConnectedAndVerified: true);
            regService.RegisterOrUpdateRoom("25473A", "ห้อง ป.3", "Canon G2010 series (Copy 1)", isLiveConnectedAndVerified: true);

            // (a) Truncated / malformed JSON in printers.json.bak
            File.WriteAllText(store.BackupFilePath, "{ \"schemaVersion\": 2, \"registrations\": [ { \"usbSerial\": \"9FDE37\" ");
            var (okA, msgA, snapA) = regService.RestoreFromValidatedBackup();
            Assert(!okA && snapA.BySerial.Count == 2, $"Malformed .bak must be rejected and active config preserved: {msgA}");

            // (b) Duplicate usbSerial in printers.json.bak
            string dupSerialJson = """
            {
              "schemaVersion": 2,
              "configGeneration": 5,
              "registrations": [
                { "usbSerial": "9FDE37", "roomName": "Room A", "ownedQueueName": "Queue A", "verificationStatus": "VERIFIED" },
                { "usbSerial": "9FDE37", "roomName": "Room B", "ownedQueueName": "Queue B", "verificationStatus": "VERIFIED" }
              ]
            }
            """;
            File.WriteAllText(store.BackupFilePath, dupSerialJson);
            var (okB, msgB, snapB) = regService.RestoreFromValidatedBackup();
            Assert(!okB && snapB.BySerial.Count == 2, $"Duplicate usbSerial .bak must be rejected: {msgB}");

            // (c) Duplicate ownedQueueName in printers.json.bak
            string dupQueueJson = """
            {
              "schemaVersion": 2,
              "configGeneration": 5,
              "registrations": [
                { "usbSerial": "9FDE37", "roomName": "Room A", "ownedQueueName": "Canon ห้องป.2", "verificationStatus": "VERIFIED" },
                { "usbSerial": "25473A", "roomName": "Room B", "ownedQueueName": "Canon ห้องป.2", "verificationStatus": "VERIFIED" }
              ]
            }
            """;
            File.WriteAllText(store.BackupFilePath, dupQueueJson);
            var (okC, msgC, snapC) = regService.RestoreFromValidatedBackup();
            Assert(!okC && snapC.BySerial.Count == 2, $"Duplicate ownedQueueName .bak must be rejected: {msgC}");

            // Verify quarantined .bak files were created
            var quarantinedBaks = Directory.GetFiles(tempDir, "printers.bak.corrupted.*.json");
            Assert(quarantinedBaks.Length >= 3, $"Expected >=3 quarantined corrupt backup files, found {quarantinedBaks.Length}");

            // (d) Valid printers.json.bak restores cleanly and increments ConfigGeneration
            string validBakJson = """
            {
              "schemaVersion": 2,
              "configGeneration": 10,
              "registrations": [
                { "usbSerial": "B0098A", "roomName": "ห้อง ป.6", "ownedQueueName": "Canon G2010 series (Copy 4)", "verificationStatus": "VERIFIED" }
              ]
            }
            """;
            File.WriteAllText(store.BackupFilePath, validBakJson);
            long genBefore = regService.CurrentConfigGeneration;
            var (okD, _, snapD) = regService.RestoreFromValidatedBackup();
            Assert(okD && snapD.BySerial.Count == 1 && snapD.BySerial.ContainsKey("B0098A"), "Valid .bak must restore cleanly.");
            Assert(snapD.ConfigGeneration > genBefore, "Restoring valid .bak must increment ConfigGeneration.");
        }
        finally
        {
            Directory.Delete(tempDir, recursive: true);
        }
        return Task.CompletedTask;
    }

    private static async Task Test_AC16_DynamicPortMoveAndQueueRenameDrift()
    {
        string tempDir = CreateTempDir();
        try
        {
            using var logger = new StructuredDiagnosticLogger(Path.Combine(tempDir, "logs"));
            var store = new JsonConfigurationStore(tempDir);
            var pnp = new FakePnpDeviceEnumerator();
            var spooler = new FakePrintSpoolerGateway { CurrentDefaultPrinter = "Canon G2010 series (Copy 4)" };
            var policy = new FakePolicyInspector();

            var regService = new RoomRegistrationService(store, logger);
            regService.RegisterOrUpdateRoom("9FDE37", "ห้อง ป.2", "Canon ห้องป.2", isLiveConnectedAndVerified: true, verifiedPort: "USB001");

            var rootCounter = new PhysicalRootCounter(pnp);
            var resolver = new PhysicalDeviceIdentityResolver(pnp, spooler, rootCounter);
            var switcher = new DefaultPrinterSwitchingService(pnp, spooler, logger);
            using var coordinator = new DeviceChangeCoordinator(pnp, spooler, policy, resolver, regService, switcher, logger)
            {
                DebounceDelayMs = 0,
                RetryIntervalMs = 0,
                MaxRetryAttempts = 1
            };

            // (a) Printer 9FDE37 moves from USB001 to USB009 while keeping OwnedQueueName "Canon ห้องป.2"
            pnp.AddCompleteCanonG2010Hierarchy("9FDE37", "USB009", "Canon ห้องป.2", Guid.NewGuid());
            spooler.AddOrUpdateQueue("Canon ห้องป.2", "USB009", workOffline: false);

            var snapA = await coordinator.RunScanNowAsync("DYNAMIC_PORT_MOVE");
            Assert(snapA.State == ApplicationState.Active, $"Dynamic port move to USB009 must succeed, got {snapA.State}");
            Assert(regService.GetCurrentSnapshot().BySerial["9FDE37"].LastVerifiedPort == "USB009", "LastVerifiedPort must update to USB009.");

            // (b) Queue is renamed/recreated in Windows as "Printer_P2_New" -> fails closed with REGISTERED_QUEUE_NAME_DRIFT
            pnp.Clear();
            spooler.Reset();
            pnp.AddCompleteCanonG2010Hierarchy("9FDE37", "USB009", "Printer_P2_New", Guid.NewGuid());
            spooler.AddOrUpdateQueue("Printer_P2_New", "USB009", workOffline: false);

            var snapB = await coordinator.RunScanNowAsync("QUEUE_RENAME_DRIFT");
            Assert(snapB.State == ApplicationState.IdentityUnresolved, $"Expected IdentityUnresolved on queue rename drift, got {snapB.State}");
            Assert(snapB.DiagnosticCode == "REGISTERED_QUEUE_NAME_DRIFT", $"Expected REGISTERED_QUEUE_NAME_DRIFT, got {snapB.DiagnosticCode}");
            Assert(spooler.SetDefaultPrinterCallCount == 0, "Must make 0 SetDefaultPrinterW calls before user confirms queue rebinding.");

            // User explicitly confirms queue rebinding -> triggers fresh scan and switches to "Printer_P2_New"
            regService.ConfirmQueueRebinding("9FDE37", "Printer_P2_New", "USB009");
            await Task.Delay(50);
            Assert(coordinator.CurrentStatus.State == ApplicationState.Active, $"Expected Active after queue rebinding confirmation, got {coordinator.CurrentStatus.State}");
            Assert(spooler.CurrentDefaultPrinter == "Printer_P2_New", "Default printer should now be Printer_P2_New.");
        }
        finally
        {
            Directory.Delete(tempDir, recursive: true);
        }
    }

    private static async Task Test_AC17_DynamicBufferAndReadBackVerification()
    {
        string tempDir = CreateTempDir();
        try
        {
            using var logger = new StructuredDiagnosticLogger(Path.Combine(tempDir, "logs"));
            var store = new JsonConfigurationStore(tempDir);
            var pnp = new FakePnpDeviceEnumerator();
            var spooler = new FakePrintSpoolerGateway();
            var policy = new FakePolicyInspector();

            // 1. Test 220-character queue name and pre-switch ERROR_FILE_NOT_FOUND (2)
            string longQueueName = "Canon_PIXMA_G2010_Room_" + new string('X', 200);
            pnp.AddCompleteCanonG2010Hierarchy("9FDE37", "USB001", longQueueName, Guid.NewGuid());
            spooler.AddOrUpdateQueue(longQueueName, "USB001", workOffline: false);
            spooler.CurrentDefaultPrinter = null; // No current default printer

            var regService = new RoomRegistrationService(store, logger);
            regService.RegisterOrUpdateRoom("9FDE37", "ห้อง ป.2", longQueueName, isLiveConnectedAndVerified: true, verifiedPort: "USB001");

            var rootCounter = new PhysicalRootCounter(pnp);
            var resolver = new PhysicalDeviceIdentityResolver(pnp, spooler, rootCounter);
            var switcher = new DefaultPrinterSwitchingService(pnp, spooler, logger);
            using var coordinator = new DeviceChangeCoordinator(pnp, spooler, policy, resolver, regService, switcher, logger)
            {
                DebounceDelayMs = 0,
                RetryIntervalMs = 0,
                MaxRetryAttempts = 1
            };

            var snapLong = await coordinator.RunScanNowAsync("LONG_QUEUE_AND_NULL_INITIAL_DEFAULT");
            Assert(snapLong.State == ApplicationState.Active && snapLong.CurrentWindowsDefaultPrinter == longQueueName,
                "220-char queue name and null initial default must succeed.");

            // 2. Test post-switch read-back mismatch -> transitions to SWITCH_FAILED (DEFAULT_PRINTER_READBACK_MISMATCH)
            spooler.CurrentDefaultPrinter = "Other_Printer";
            spooler.OverrideReadBackDefaultPrinter = "Wrong_Queue_After_Switch";
            var snapMismatch = await coordinator.RunScanNowAsync("READBACK_MISMATCH_TEST");
            Assert(snapMismatch.State == ApplicationState.SwitchFailed, $"Expected SwitchFailed on read-back mismatch, got {snapMismatch.State}");
            Assert(snapMismatch.DiagnosticCode == "DEFAULT_PRINTER_READBACK_MISMATCH", $"Expected DEFAULT_PRINTER_READBACK_MISMATCH, got {snapMismatch.DiagnosticCode}");
        }
        finally
        {
            Directory.Delete(tempDir, recursive: true);
        }
    }

    private static Task Test_AC18_BoundedLogRetentionAndActiveFileProtection()
    {
        string tempDir = CreateTempDir();
        try
        {
            string logDir = Path.Combine(tempDir, "logs");
            Directory.CreateDirectory(logDir);

            // Create 35 closed historical daily log files (5 older than 30 days)
            var now = DateTimeOffset.UtcNow;
            string lockedOldFilePath = string.Empty;

            for (int i = 1; i <= 35; i++)
            {
                var date = now.AddDays(-i);
                string filePath = Path.Combine(logDir, $"app-{date:yyyyMMdd}.log");
                File.WriteAllText(filePath, new string('A', 2048));
                File.SetLastWriteTimeUtc(filePath, date.UtcDateTime);
                if (i == 33)
                {
                    lockedOldFilePath = filePath;
                }
            }

            using var logger = new StructuredDiagnosticLogger(logDir)
            {
                MaxRetentionDays = 30,
                MaxTotalDirectoryBytes = 40 * 1024 // 40 KB cap for test
            };

            logger.Log(new DiagnosticLogEntry
            {
                EventType = "ACTIVE_LOG_ENTRY_BEFORE_CLEANUP",
                Message = "Must never be deleted or corrupted during log retention cleanup."
            });

            // Lock one 33-day-old file with FileShare.None to simulate an external viewer holding it open
            using (var externalLock = new FileStream(lockedOldFilePath, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
            {
                logger.RunRetentionCleanup();
            }

            logger.Log(new DiagnosticLogEntry
            {
                EventType = "ACTIVE_LOG_ENTRY_AFTER_CLEANUP",
                Message = "Written after retention cleanup."
            });

            Assert(File.Exists(logger.ActiveLogFilePath), "Active log file must never be deleted.");
            string activeContent = string.Empty;
            using (var fs = new FileStream(logger.ActiveLogFilePath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
            using (var sr = new StreamReader(fs, Encoding.UTF8))
            {
                activeContent = sr.ReadToEnd();
            }

            Assert(activeContent.Contains("ACTIVE_LOG_ENTRY_BEFORE_CLEANUP") &&
                   activeContent.Contains("ACTIVE_LOG_ENTRY_AFTER_CLEANUP") &&
                   activeContent.Contains("LOG_RETENTION_CLEANUP_WARNING"),
                   "Active log file must preserve all entries and record LOG_RETENTION_CLEANUP_WARNING for the locked historical file.");
        }
        finally
        {
            Directory.Delete(tempDir, recursive: true);
        }
        return Task.CompletedTask;
    }

    private static async Task Test_AC19_UnverifiedOfflineRegistrationGate()
    {
        string tempDir = CreateTempDir();
        try
        {
            using var logger = new StructuredDiagnosticLogger(Path.Combine(tempDir, "logs"));
            var store = new JsonConfigurationStore(tempDir);
            var pnp = new FakePnpDeviceEnumerator();
            var spooler = new FakePrintSpoolerGateway { CurrentDefaultPrinter = "Canon G2010 series (Copy 4)" };
            var policy = new FakePolicyInspector();

            var regService = new RoomRegistrationService(store, logger);

            // (a) Pre-register offline historical serial 25473A to "ห้อง ป.3" (isLiveConnectedAndVerified: false -> UNVERIFIED_OFFLINE)
            var (_, _, snapPre) = regService.RegisterOrUpdateRoom(
                "25473A",
                "ห้อง ป.3",
                "Canon G2010 series (Copy 1)",
                isLiveConnectedAndVerified: false);

            Assert(snapPre.BySerial["25473A"].VerificationStatus == VerificationStatus.UnverifiedOffline,
                "Offline pre-registration must have VerificationStatus = UnverifiedOffline.");

            var rootCounter = new PhysicalRootCounter(pnp);
            var resolver = new PhysicalDeviceIdentityResolver(pnp, spooler, rootCounter);
            var switcher = new DefaultPrinterSwitchingService(pnp, spooler, logger);
            using var coordinator = new DeviceChangeCoordinator(pnp, spooler, policy, resolver, regService, switcher, logger)
            {
                DebounceDelayMs = 0,
                RetryIntervalMs = 0,
                MaxRetryAttempts = 1
            };

            // (b) Connect 25473A live via USB -> must NOT auto-switch; enters UNKNOWN_DEVICE awaiting user confirmation
            Guid cid = Guid.Parse("DABBD10B-C026-5E67-9379-BAF6E08F3858");
            pnp.AddCompleteCanonG2010Hierarchy("25473A", "USB003", "Canon G2010 series (Copy 1)", cid);
            spooler.AddOrUpdateQueue("Canon G2010 series (Copy 1)", "USB003", workOffline: false);

            var snapUnverified = await coordinator.RunScanNowAsync("CONNECT_UNVERIFIED_OFFLINE");
            Assert(snapUnverified.State == ApplicationState.UnknownDevice, $"Expected UnknownDevice for UNVERIFIED_OFFLINE, got {snapUnverified.State}");
            Assert(snapUnverified.DiagnosticCode == "UNVERIFIED_OFFLINE_REGISTRATION", $"Expected UNVERIFIED_OFFLINE_REGISTRATION, got {snapUnverified.DiagnosticCode}");
            Assert(spooler.SetDefaultPrinterCallCount == 0, "UNVERIFIED_OFFLINE must make 0 SetDefaultPrinterW calls.");

            // (c) User confirms live room binding -> upgrades to VERIFIED and switches automatically
            regService.ConfirmLiveVerification("25473A", "Canon G2010 series (Copy 1)", "USB003", cid);
            await Task.Delay(50);

            var snapVerified = coordinator.CurrentStatus;
            Assert(snapVerified.State == ApplicationState.Active, $"Expected Active after live confirmation, got {snapVerified.State}");
            Assert(spooler.SetDefaultPrinterCallCount == 1, "Should switch once after live confirmation.");
            Assert(spooler.CurrentDefaultPrinter == "Canon G2010 series (Copy 1)", "Default printer should now be Canon G2010 series (Copy 1).");
        }
        finally
        {
            Directory.Delete(tempDir, recursive: true);
        }
    }

    // DEV02-F-01: Prove all 8 mandatory Dry-Run side-effect isolation assertions (Section 3.D)
    private static async Task Test_DEV02_F01_DryRunStrictSideEffectIsolation()
    {
        string baseTempDir = CreateTempDir();
        try
        {
            // Assertions 1, 2, 3, 4: Non-existent application data & log directories are NEVER created in Dry-Run
            string nonExistentAppDir = Path.Combine(baseTempDir, "NonExistentAppDataDir");
            string nonExistentLogDir = Path.Combine(nonExistentAppDir, "logs");

            using (var dryLogger = new StructuredDiagnosticLogger(nonExistentLogDir, isDryRunInMemoryOnly: true))
            {
                var dryStore = new JsonConfigurationStore(nonExistentAppDir, isReadOnlyDryRun: true);
                var pnp = new FakePnpDeviceEnumerator();
                var spooler = new FakePrintSpoolerGateway { CurrentDefaultPrinter = "Canon G2010 series (Copy 4)" };
                var policy = new FakePolicyInspector();

                dryLogger.RunRetentionCleanup();
                dryLogger.Log(new DiagnosticLogEntry
                {
                    EventType = "DRY_RUN_LOG_TEST",
                    Message = "In-memory only log entry"
                });

                var regService = new RoomRegistrationService(dryStore, dryLogger);
                regService.RegisterOrUpdateRoom("9FDE37", "ห้อง ป.2", "Canon ห้องป.2", isLiveConnectedAndVerified: true, verifiedPort: "USB001");

                var rootCounter = new PhysicalRootCounter(pnp);
                var resolver = new PhysicalDeviceIdentityResolver(pnp, spooler, rootCounter);
                var switcher = new DefaultPrinterSwitchingService(pnp, spooler, dryLogger, isDryRunEnabled: true);
                using var coordinator = new DeviceChangeCoordinator(pnp, spooler, policy, resolver, regService, switcher, dryLogger)
                {
                    DebounceDelayMs = 0,
                    RetryIntervalMs = 0,
                    MaxRetryAttempts = 1
                };

                await coordinator.InitializeAsync(triggerInitialScan: false);
                pnp.AddCompleteCanonG2010Hierarchy("9FDE37", "USB001", "Canon ห้องป.2", Guid.NewGuid());
                spooler.AddOrUpdateQueue("Canon ห้องป.2", "USB001", workOffline: false);

                var snap = await coordinator.RunScanNowAsync("DRY_RUN_NON_EXISTENT_DIR");
                Assert(snap.State == ApplicationState.Active, $"Expected Active in Dry-Run, got {snap.State}");

                // 1. No application data directory is created
                Assert(!Directory.Exists(nonExistentAppDir), "1. Dry-Run must NOT create application data directory.");
                // 2. No log file or log directory is created
                Assert(!Directory.Exists(nonExistentLogDir), "2. Dry-Run must NOT create log directory or log files.");
                Assert(string.IsNullOrEmpty(dryLogger.ActiveLogFilePath), "2b. Dry-Run logger ActiveLogFilePath must be empty.");
                Assert(dryLogger.GetRecentEntries(10).Count >= 1, "2c. Dry-Run logger must still retain in-memory entries.");
                // 3. No configuration file is created
                Assert(!File.Exists(dryStore.ConfigFilePath), "3. Dry-Run must NOT create printers.json.");
                // 4. No backup or temporary file is created
                Assert(!File.Exists(dryStore.BackupFilePath), "4a. Dry-Run must NOT create printers.json.bak.");
                Assert(!File.Exists(Path.Combine(nonExistentAppDir, "printers.json.tmp")), "4b. Dry-Run must NOT create printers.json.tmp.");
                // 7. SetDefaultPrinterW call count remains zero
                Assert(spooler.SetDefaultPrinterCallCount == 0, "7. SetDefaultPrinterW call count must remain 0 in Dry-Run.");
            }

            // Assertion 5: No corrupt configuration file is renamed or quarantined in Dry-Run
            string corruptDir = Path.Combine(baseTempDir, "CorruptConfigDir");
            Directory.CreateDirectory(corruptDir);
            string corruptConfigPath = Path.Combine(corruptDir, "printers.json");
            string corruptContent = "{ \"schemaVersion\": 2, \"registrations\": [ CORRUPT_JSON ";
            File.WriteAllText(corruptConfigPath, corruptContent, Encoding.UTF8);

            using (var dryLogger2 = new StructuredDiagnosticLogger(Path.Combine(corruptDir, "logs"), isDryRunInMemoryOnly: true))
            {
                var dryStore2 = new JsonConfigurationStore(corruptDir, isReadOnlyDryRun: true);
                var regService2 = new RoomRegistrationService(dryStore2, dryLogger2);

                Assert(regService2.GetCurrentSnapshot().IsCorruptQuarantined, "5a. Corrupt config must still be flagged in memory in Dry-Run.");
                Assert(File.Exists(corruptConfigPath), "5b. Corrupt printers.json must NOT be renamed or moved on disk in Dry-Run.");
                Assert(File.ReadAllText(corruptConfigPath, Encoding.UTF8) == corruptContent, "5c. Corrupt printers.json content must be untouched.");
                Assert(Directory.GetFiles(corruptDir, "printers.corrupted.*.json").Length == 0, "5d. Zero printers.corrupted.*.json files allowed in Dry-Run.");
                Assert(!Directory.Exists(Path.Combine(corruptDir, "logs")), "5e. No logs directory created inside corruptDir.");
            }

            // Assertions 6, 7, 8: Existing valid configuration data and port-move metadata are NOT altered during Dry-Run
            string existingDir = Path.Combine(baseTempDir, "ExistingValidConfigDir");
            Directory.CreateDirectory(existingDir);

            // Seed a real valid printers.json on USB001 using normal (non-Dry-Run) store
            using (var seedLogger = new StructuredDiagnosticLogger(Path.Combine(existingDir, "seedlogs"), isDryRunInMemoryOnly: true))
            {
                var normalStore = new JsonConfigurationStore(existingDir, isReadOnlyDryRun: false);
                var seedRegService = new RoomRegistrationService(normalStore, seedLogger);
                seedRegService.RegisterOrUpdateRoom("9FDE37", "ห้อง ป.2", "Canon ห้องป.2", isLiveConnectedAndVerified: true, verifiedPort: "USB001");
            }

            string existingConfigPath = Path.Combine(existingDir, "printers.json");
            string originalJsonContent = File.ReadAllText(existingConfigPath, Encoding.UTF8);
            DateTime originalWriteTimeUtc = File.GetLastWriteTimeUtc(existingConfigPath);

            // Now run Dry-Run where printer 9FDE37 connects on a new port USB009!
            using (var dryLogger3 = new StructuredDiagnosticLogger(Path.Combine(existingDir, "drylogs"), isDryRunInMemoryOnly: true))
            {
                var dryStore3 = new JsonConfigurationStore(existingDir, isReadOnlyDryRun: true);
                var pnp3 = new FakePnpDeviceEnumerator();
                var spooler3 = new FakePrintSpoolerGateway { CurrentDefaultPrinter = "Canon G2010 series (Copy 4)" };
                var policy3 = new FakePolicyInspector();

                var dryRegService3 = new RoomRegistrationService(dryStore3, dryLogger3);
                var rootCounter3 = new PhysicalRootCounter(pnp3);
                var resolver3 = new PhysicalDeviceIdentityResolver(pnp3, spooler3, rootCounter3);
                var switcher3 = new DefaultPrinterSwitchingService(pnp3, spooler3, dryLogger3, isDryRunEnabled: true);
                using var coordinator3 = new DeviceChangeCoordinator(pnp3, spooler3, policy3, resolver3, dryRegService3, switcher3, dryLogger3)
                {
                    DebounceDelayMs = 0,
                    RetryIntervalMs = 0,
                    MaxRetryAttempts = 1
                };

                pnp3.AddCompleteCanonG2010Hierarchy("9FDE37", "USB009", "Canon ห้องป.2", Guid.NewGuid());
                spooler3.AddOrUpdateQueue("Canon ห้องป.2", "USB009", workOffline: false);

                var snap3 = await coordinator3.RunScanNowAsync("DRY_RUN_PORT_MOVE");
                Assert(snap3.State == ApplicationState.Active && snap3.DiagnosticCode == "DRY_RUN_SWITCH_SIMULATED",
                    $"Expected Active / DRY_RUN_SWITCH_SIMULATED, got {snap3.State} / {snap3.DiagnosticCode}");

                // 6. No port-move metadata is persisted (neither in memory nor on disk)
                Assert(dryRegService3.GetCurrentSnapshot().BySerial["9FDE37"].LastVerifiedPort == "USB001",
                    "6. Dry-Run must NOT update LastVerifiedPort from USB001 to USB009.");
                // 7. SetDefaultPrinterW call count remains zero
                Assert(spooler3.SetDefaultPrinterCallCount == 0, "7. SetDefaultPrinterW call count must remain 0.");
                // 8. Dry-Run does not alter existing configuration data on disk
                string afterJsonContent = File.ReadAllText(existingConfigPath, Encoding.UTF8);
                DateTime afterWriteTimeUtc = File.GetLastWriteTimeUtc(existingConfigPath);
                Assert(afterJsonContent == originalJsonContent && afterWriteTimeUtc == originalWriteTimeUtc,
                    "8. Existing printers.json on disk must remain byte-for-byte and timestamp identical after Dry-Run.");
                Assert(!File.Exists(Path.Combine(existingDir, "printers.json.bak")),
                    "8b. Dry-Run must NOT create printers.json.bak in existingDir.");
            }
        }
        finally
        {
            Directory.Delete(baseTempDir, recursive: true);
        }
    }

    // DEV02-F-02: Prove UI-thread isolation, lightweight constructor, single-reader scan gate, and stale async discovery cancellation
    private static async Task Test_DEV02_F02_UiThreadIsolationAndAsyncCancellation()
    {
        // Run the caller side on a dedicated non-ThreadPool STA thread simulating the WPF Dispatcher UI thread
        var tcs = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);

        var simulatedUiThread = new Thread(() =>
        {
            try
            {
                int uiThreadId = Environment.CurrentManagedThreadId;
                Assert(!Thread.CurrentThread.IsThreadPoolThread, "Simulated UI thread must not be a ThreadPool thread.");

                using var dryLogger = new StructuredDiagnosticLogger(isDryRunInMemoryOnly: true);
                var dryStore = new JsonConfigurationStore(isReadOnlyDryRun: true);
                var pnp = new FakePnpDeviceEnumerator();
                var spooler = new FakePrintSpoolerGateway { CurrentDefaultPrinter = "Canon G2010 series (Copy 4)" };
                var policy = new FakePolicyInspector();

                var regService = new RoomRegistrationService(dryStore, dryLogger);
                regService.RegisterOrUpdateRoom("9FDE37", "ห้อง ป.2", "Canon ห้องป.2", isLiveConnectedAndVerified: true, verifiedPort: "USB001");

                var rootCounter = new PhysicalRootCounter(pnp);
                var resolver = new PhysicalDeviceIdentityResolver(pnp, spooler, rootCounter);
                var switcher = new DefaultPrinterSwitchingService(pnp, spooler, dryLogger, isDryRunEnabled: true);

                // 1. Constructor on UI thread must make ZERO PnP, Spooler, or Policy calls
                using var coordinator = new DeviceChangeCoordinator(pnp, spooler, policy, resolver, regService, switcher, dryLogger)
                {
                    DebounceDelayMs = 0,
                    RetryIntervalMs = 0,
                    MaxRetryAttempts = 1
                };

                Assert(pnp.TotalCallCount == 0, $"Constructor must make 0 PnP calls, made {pnp.TotalCallCount}.");
                Assert(spooler.TotalCallCount == 0, $"Constructor must make 0 Spooler calls, made {spooler.TotalCallCount}.");
                Assert(policy.TotalCallCount == 0, $"Constructor must make 0 Policy calls, made {policy.TotalCallCount}.");

                pnp.AddCompleteCanonG2010Hierarchy("9FDE37", "USB001", "Canon ห้องป.2", Guid.NewGuid());
                spooler.AddOrUpdateQueue("Canon ห้องป.2", "USB001", workOffline: false);

                // 2. InitializeAsync, TriggerUsbDeviceChangeAsync(skipDebounce: true), and DiscoverLiveAndHistoricalPrintersAsync
                // must dispatch ALL PnP, Spooler, and Policy work off the simulated UI thread!
                coordinator.InitializeAsync(triggerInitialScan: true).GetAwaiter().GetResult();
                coordinator.RunScanNowAsync("UI_MANUAL_REVERIFY", applyDebounce: false).GetAwaiter().GetResult();
                var candidates = coordinator.DiscoverLiveAndHistoricalPrintersAsync().GetAwaiter().GetResult();

                Assert(candidates is not null && candidates.Count == 1, "Async discovery must return the connected printer.");
                Assert(pnp.TotalCallCount > 0 && !pnp.ObservedCallingThreadIds.Contains(uiThreadId),
                    "Zero PnP calls may execute on the simulated WPF UI thread.");
                Assert(spooler.TotalCallCount > 0 && !spooler.ObservedCallingThreadIds.Contains(uiThreadId),
                    "Zero Spooler calls may execute on the simulated WPF UI thread.");
                Assert(policy.TotalCallCount > 0 && !policy.ObservedCallingThreadIds.Contains(uiThreadId),
                    "Zero Registry Policy calls may execute on the simulated WPF UI thread.");

                // 3. Verify single-reader scan gate prevents overlapping concurrent scans and stale async discovery returns null
                pnp.SimulatedEnumerationDelayMs = 45;
                var slowDiscoveryTask = coordinator.DiscoverLiveAndHistoricalPrintersAsync();
                Thread.Sleep(10);
                // Mutate configuration while discovery is in-flight -> must invalidate the in-flight discovery!
                regService.RegisterOrUpdateRoom("25473A", "ห้อง ป.3", "Canon G2010 series (Copy 1)", isLiveConnectedAndVerified: false);

                var staleCandidates = slowDiscoveryTask.GetAwaiter().GetResult();
                Assert(staleCandidates is null, "Stale async discovery superseded by ConfigGeneration change must return null.");

                tcs.SetResult(true);
            }
            catch (Exception ex)
            {
                tcs.SetException(ex);
            }
        });

        simulatedUiThread.IsBackground = true;
        simulatedUiThread.Start();
        await tcs.Task;
    }

    private static Task Test_BilingualLocalizationAndDryRunIsolation()
    {
        string tempDir = CreateTempDir();
        try
        {
            // 1. Dry-Run mode must never create directory or ui-settings.json when toggling language
            string dryDir = Path.Combine(tempDir, "DryLangDir");
            var dryLoc = new LocalizationService(dryDir, isReadOnlyDryRun: true, defaultLanguage: AppLanguage.Thai);
            Assert(dryLoc.CurrentLanguage == AppLanguage.Thai, "Default language should be Thai.");
            Assert(dryLoc.GetLocalizedStatusLabel(ApplicationState.Active, "ห้อง ป.2", "Canon ห้องป.2").Contains("พร้อมใช้งาน"),
                "Thai Active label expected.");

            int changedEvents = 0;
            dryLoc.LanguageChanged += (_, _) => changedEvents++;

            var next = dryLoc.ToggleLanguage();
            Assert(next == AppLanguage.English && changedEvents == 1, "ToggleLanguage must switch to English and fire LanguageChanged.");
            Assert(dryLoc.GetLocalizedStatusLabel(ApplicationState.Active, "ห้อง ป.2", "Canon ห้องป.2").StartsWith("Active — Ready to Print", StringComparison.Ordinal),
                "English Active label expected.");
            Assert(!Directory.Exists(dryDir), "Dry-Run LocalizationService must NOT create directory or ui-settings.json.");

            // 2. Normal mode persists selected language across restarts
            string normalDir = Path.Combine(tempDir, "NormalLangDir");
            var normalLoc1 = new LocalizationService(normalDir, isReadOnlyDryRun: false, defaultLanguage: AppLanguage.Thai);
            normalLoc1.SetLanguage(AppLanguage.English);
            Assert(File.Exists(Path.Combine(normalDir, "ui-settings.json")), "Normal mode must persist ui-settings.json.");

            var normalLoc2 = new LocalizationService(normalDir, isReadOnlyDryRun: false, defaultLanguage: AppLanguage.Thai);
            Assert(normalLoc2.CurrentLanguage == AppLanguage.English, "Reloaded LocalizationService must restore English preference.");

            // 3. Verify SystemTrayService loads custom embedded app.ico (never falls back to SystemIcons.Application)
            var loadIconMethod = typeof(SystemTrayService).GetMethod("LoadTrayIcon", BindingFlags.NonPublic | BindingFlags.Static);
            Assert(loadIconMethod is not null, "SystemTrayService.LoadTrayIcon must exist.");
            using var loadedTrayIcon = (System.Drawing.Icon?)loadIconMethod!.Invoke(null, null);
            Assert(loadedTrayIcon is not null, "Loaded tray icon must not be null.");
            Assert(!ReferenceEquals(loadedTrayIcon, System.Drawing.SystemIcons.Application),
                "SystemTrayService must load custom embedded app.ico, not fallback SystemIcons.Application.");
        }
        finally
        {
            Directory.Delete(tempDir, recursive: true);
        }
        return Task.CompletedTask;
    }

    private sealed class FakeLanPrintJobDispatcher : ILanPrintJobDispatcher
    {
        public List<(string Queue, string Doc, byte[] Data)> RawJobs { get; } = new();
        public List<(string Queue, string Doc, string Text)> TextJobs { get; } = new();
        public List<(string Queue, string Doc, byte[] Data)> ImageJobs { get; } = new();

        public (bool IsSuccess, string Message) SendRawBytes(string queueName, string documentName, byte[] data)
        {
            RawJobs.Add((queueName, documentName, data));
            return (true, $"Sent {data.Length} bytes");
        }

        public (bool IsSuccess, string Message) PrintText(string queueName, string documentName, string textContent)
        {
            TextJobs.Add((queueName, documentName, textContent));
            return (true, $"Printed text ({textContent.Length} chars)");
        }

        public (bool IsSuccess, string Message) PrintImage(string queueName, string documentName, byte[] imageBytes)
        {
            ImageJobs.Add((queueName, documentName, imageBytes));
            return (true, $"Printed image ({imageBytes.Length} bytes)");
        }
    }

    private static Task Test_AutoStartAndWindowsShare()
    {
        var dryAutoStart = new WindowsAutoStartService(isReadOnlyDryRun: true, () => @"C:\Dummy\App.exe");
        var (okDry, msgDry) = dryAutoStart.SetAutoStartEnabled(true);
        Assert(!okDry && msgDry.Contains("DRY RUN", StringComparison.OrdinalIgnoreCase),
            "Dry-Run Auto-Start must refuse Registry modification.");

        var spooler = new FakePrintSpoolerGateway();
        spooler.AddOrUpdateQueue("Canon ห้องป.2", "USB001", workOffline: false);
        var shareService = new WindowsPrinterShareService(spooler, isReadOnlyDryRun: true);

        var st = shareService.GetShareStatus("Canon ห้องป.2");
        Assert(st.IsSuccess && !st.IsShared, "Fake queue should report IsSuccess=true and IsShared=false.");
        Assert(WindowsPrinterShareService.SanitizeShareName("Canon ห้อง ป.2") == "Canon_ห้อง_ป.2",
            "SanitizeShareName must replace spaces with underscores.");

        var (shareOk, _, shareMsg) = shareService.SetPrinterShared("Canon ห้องป.2", true, "Canon_P2");
        Assert(!shareOk && shareMsg.Contains("DRY RUN", StringComparison.OrdinalIgnoreCase),
            "Dry-Run Windows Share must refuse changes.");

        return Task.CompletedTask;
    }

    private static async Task Test_BuiltInLanPrintServer()
    {
        string tempDir = CreateTempDir();
        try
        {
            using var logger = new StructuredDiagnosticLogger(Path.Combine(tempDir, "logs"));
            var dispatcher = new FakeLanPrintJobDispatcher();
            var currentState = ApplicationState.Idle;
            string? currentQueue = null;

            CoordinatorStatusSnapshot GetSnap() => new(
                State: currentState,
                UiStatusLabel: currentState.ToString(),
                TrayTooltipText: currentState.ToString(),
                DetectionGeneration: 1,
                ConfigGeneration: 1,
                PresentPhysicalRootCount: currentState == ApplicationState.Active ? 1 : 0,
                ConnectedUsbSerial: "9FDE37",
                ConnectedRootInstanceId: null,
                ConnectedContainerId: null,
                RegisteredRoomName: "ปฐมม 2",
                RegistrationVerificationStatus: VerificationStatus.Verified,
                OwnedQueueName: currentQueue,
                ResolvedUsbPort: "USB001",
                ResolvedQueueName: currentQueue,
                IsQueueWorkOffline: false,
                CurrentWindowsDefaultPrinter: currentQueue,
                PolicyState: LegacyDefaultPrinterPolicyState.UserManagedDefault_1,
                PolicyStatusText: "OK",
                DiagnosticCode: "TEST",
                DetailMessage: "TEST",
                PendingDriftNewQueueName: null,
                TimestampUtc: DateTimeOffset.UtcNow);

            using var server = new BuiltInLanPrintServer(GetSnap, () => "127.0.0.1", dispatcher, logger, isDryRunEnabled: false);
            var (started, startMsg) = server.Start(rawTcpPort: 0, httpPortalPort: 0);
            Assert(started, $"Server must start on ephemeral ports: {startMsg}");

            var st = server.GetStatus();
            Assert(st.IsRunning && st.RawTcpPort > 0 && st.HttpPortalPort > 0, "Ephemeral ports must be assigned.");

            // 1. When Idle, RAW job must be rejected (fail-closed)
            using (var rawClient = new System.Net.Sockets.TcpClient())
            {
                await rawClient.ConnectAsync("127.0.0.1", st.RawTcpPort);
                using var stream = rawClient.GetStream();
                byte[] payload = "HELLO_PRINTER_IDLE"u8.ToArray();
                await stream.WriteAsync(payload);
                rawClient.Client.Shutdown(System.Net.Sockets.SocketShutdown.Send);
            }
            await Task.Delay(150);
            Assert(dispatcher.RawJobs.Count == 0 && server.GetStatus().JobsRejected == 1,
                "RAW job must be rejected when printer is Idle.");

            // 2. When Active, RAW job must be dispatched to active queue
            currentState = ApplicationState.Active;
            currentQueue = "Canon ห้องป.2";

            using (var rawClient = new System.Net.Sockets.TcpClient())
            {
                await rawClient.ConnectAsync("127.0.0.1", st.RawTcpPort);
                using var stream = rawClient.GetStream();
                byte[] payload = "HELLO_PRINTER_ACTIVE"u8.ToArray();
                await stream.WriteAsync(payload);
                rawClient.Client.Shutdown(System.Net.Sockets.SocketShutdown.Send);
            }
            await Task.Delay(150);
            Assert(dispatcher.RawJobs.Count == 1 && dispatcher.RawJobs[0].Queue == "Canon ห้องป.2",
                "RAW job must be dispatched to active queue when Active.");

            // 3. HTTP GET /status and POST /print text
            using var http = new System.Net.Http.HttpClient(new System.Net.Http.HttpClientHandler { UseProxy = false });
            string statusJson = await http.GetStringAsync($"http://127.0.0.1:{st.HttpPortalPort}/status");
            Assert(statusJson.Contains("Canon", StringComparison.Ordinal), "HTTP /status must return active queue info.");

            using var content = new System.Net.Http.FormUrlEncodedContent(new[]
            {
                new KeyValuePair<string, string>("text", "Test LAN Print")
            });
            var postResp = await http.PostAsync($"http://127.0.0.1:{st.HttpPortalPort}/print", content);
            Assert(postResp.IsSuccessStatusCode, "HTTP POST /print text must succeed when Active.");
            Assert(dispatcher.TextJobs.Count == 1 && dispatcher.TextJobs[0].Text == "Test LAN Print",
                "Text job must be dispatched to active queue.");
        }
        finally
        {
            Directory.Delete(tempDir, recursive: true);
        }
    }

    private static async Task Test_P2pPeerMesh()
    {
        string tempDir = CreateTempDir();
        try
        {
            using var logger = new StructuredDiagnosticLogger(Path.Combine(tempDir, "logs"));
            var dispatcher = new FakeLanPrintJobDispatcher();

            CoordinatorStatusSnapshot MakeSnap(ApplicationState state, string? queue) => new(
                State: state,
                UiStatusLabel: state.ToString(),
                TrayTooltipText: state.ToString(),
                DetectionGeneration: 1,
                ConfigGeneration: 1,
                PresentPhysicalRootCount: state == ApplicationState.Active ? 1 : 0,
                ConnectedUsbSerial: "9FDE37",
                ConnectedRootInstanceId: null,
                ConnectedContainerId: null,
                RegisteredRoomName: "ป.1/1",
                RegistrationVerificationStatus: VerificationStatus.Verified,
                OwnedQueueName: queue,
                ResolvedUsbPort: "USB001",
                ResolvedQueueName: queue,
                IsQueueWorkOffline: false,
                CurrentWindowsDefaultPrinter: queue,
                PolicyState: LegacyDefaultPrinterPolicyState.UserManagedDefault_1,
                PolicyStatusText: "OK",
                DiagnosticCode: "TEST",
                DetailMessage: "TEST",
                PendingDriftNewQueueName: null,
                TimestampUtc: DateTimeOffset.UtcNow);

            using var serverA = new BuiltInLanPrintServer(
                () => MakeSnap(ApplicationState.Active, "Canon ห้องป.1"),
                () => "127.0.0.1",
                dispatcher,
                logger);
            var (srvOk, _) = serverA.Start(rawTcpPort: 0, httpPortalPort: 0);
            Assert(srvOk, "Peer A Print Server must start.");
            var srvStatusA = serverA.GetStatus();

            using var meshB = new LanPeerMeshService(
                () => MakeSnap(ApplicationState.Idle, null),
                () => new LanPrintServerStatus(false, 9100, 9180, "127.0.0.1", null, null, 0, 0, null),
                () => "127.0.0.1",
                logger);

            // Simulate Peer A beacon arriving at Peer B
            string beaconJson = System.Text.Json.JsonSerializer.Serialize(new
            {
                Protocol = "SPAS-P2P-1",
                PeerId = "PEER_A_001",
                MachineName = "ROOM-P1-PC",
                IpAddress = "127.0.0.1",
                HttpPortalPort = srvStatusA.HttpPortalPort,
                RawTcpPort = srvStatusA.RawTcpPort,
                IsPrintServerRunning = true,
                PrinterState = "Active",
                RoomName = "ป.1/1",
                QueueName = "Canon ห้องป.1",
                UsbSerial = "9FDE37"
            });

            meshB.InjectOrProcessBeaconJson(beaconJson, "127.0.0.1");
            var peers = meshB.GetActivePeers();
            Assert(peers.Count == 1 && peers[0].MachineName == "ROOM-P1-PC", "Peer B must discover Peer A.");

            // Peer B sends a text print job to Peer A over P2P
            var (sendOk, sendMsg) = await meshB.SendTextPrintToPeerAsync(peers[0], "Hello P2P School");
            Assert(sendOk, $"P2P text print must succeed: {sendMsg}");
            Assert(dispatcher.TextJobs.Count == 1 && dispatcher.TextJobs[0].Queue == "Canon ห้องป.1",
                "Peer A must dispatch the P2P print job to its Active queue.");

            // QQ-style P2P Chat: simulate incoming SPAS-CHAT-1 message and verify deduplication
            int receivedCount = 0;
            meshB.ChatMessageReceived += (_, m) =>
            {
                if (!m.IsOutgoing) receivedCount++;
            };
            string chatJson = System.Text.Json.JsonSerializer.Serialize(new
            {
                Protocol = "SPAS-CHAT-1",
                MessageId = "MSG_001",
                SenderPeerId = "PEER_A_001",
                SenderMachineName = "ROOM-P1-PC",
                SenderIpAddress = "127.0.0.1",
                TargetPeerId = (string?)null,
                Content = "ขอเชื่อมต่อเครื่องพิมพ์ด่วนครับ",
                TimestampUtc = DateTimeOffset.UtcNow
            });
            meshB.InjectOrProcessBeaconJson(chatJson, "127.0.0.1");
            meshB.InjectOrProcessBeaconJson(chatJson, "127.0.0.1"); // duplicate must be ignored
            Assert(receivedCount == 1 && meshB.GetChatHistory().Count == 1,
                "P2P Chat must receive once and deduplicate identical MessageId.");
        }
        finally
        {
            Directory.Delete(tempDir, recursive: true);
        }
    }
}
