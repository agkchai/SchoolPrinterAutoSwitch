# SCHOOL PRINTER AUTO SWITCH — PHASE 1 IMPLEMENTATION PLAN & ACCEPTANCE CRITERIA

**Version:** 1.1  
**Status:** PLANNING — PENDING USER APPROVAL (GATE 1 & GATE 2)  
**Project Directory:** `D:\SchoolPrinterAutoSwitch`  
**Target OS:** Windows 10 / Windows 11  
**Printer Model:** Canon PIXMA G2010 (`VID_04A9&PID_183A`)  
**Expected Physical Devices:** 5–10 physical printers  

---

## 1. Document Control and Version History

| Version | Date (Host Clock) | Author / Agent | Status | Summary of Changes |
|---|---|---|---|---|
| **1.0** | 2026-11-19 | Project Specification | Superseded | Initial Phase 1 Implementation Plan & Acceptance Criteria (`WP-01`–`WP-10`, `AC-01`–`AC-10`, 11-state machine, 5 release gates). |
| **1.1** | 2026-11-19T16:13:00+07:00 | Google Antigravity | **Current — Pending Gate 1 Approval** | Incorporates all findings (`H-01`–`H-03`, `M-01`–`M-05`, `L-01`–`L-02`) from [SCHOOL-PRINTER-AUTO-SWITCH-PHASE-1-INDEPENDENT-PLAN-REVIEW.md](file:///D:/SchoolPrinterAutoSwitch/SCHOOL-PRINTER-AUTO-SWITCH-PHASE-1-INDEPENDENT-PLAN-REVIEW.md) using [SCHOOL-PRINTER-AUTO-SWITCH-HARDWARE-AUDIT-REPORT.md](file:///D:/SchoolPrinterAutoSwitch/SCHOOL-PRINTER-AUTO-SWITCH-HARDWARE-AUDIT-REPORT.md) as the hardware evidence baseline. Adds evidence classifications (`VERIFIED`, `DESIGN REQUIREMENT`, `ASSUMPTION — REQUIRES VALIDATION`, `NOT YET TESTED`), finding-to-requirement traceability matrix, expanded state transitions, and strengthened objective acceptance criteria (`AC-01`–`AC-14`). |

### Evidence Classification Legend

Throughout this document, technical claims are explicitly tagged to distinguish proven facts from design requirements and untested items:

- **`[VERIFIED]`** — Proven directly by read-only inspection on the host computer during Phase 0.
- **`[DESIGN REQUIREMENT]`** — Mandatory engineering constraint for Phase 1 implementation.
- **`[ASSUMPTION — REQUIRES VALIDATION]`** — Technical expectation based on Windows architecture that must be validated during testing.
- **`[NOT YET TESTED]`** — Capability or behavior that has not yet been executed on live hardware or across all target OS versions.

---

## 2. Project Objectives and Scope

### 2.1 Core Objective

Build a Windows desktop and System Tray application in C# (`.NET 10 LTS` / WPF) that automatically detects when a physical Canon PIXMA G2010 USB printer is connected, identifies the physical unit by its hardware USB Serial Number, resolves and verifies its corresponding Windows Print Spooler queue, maps it to a user-registered classroom/room, and switches the Windows Default Printer when—and only when—exactly one unambiguous, registered physical device is connected.

### 2.2 Functional Objectives (`[DESIGN REQUIREMENT]`)

1. Detect Canon PIXMA G2010 USB connection and disconnection events.
2. Identify the connected physical device by its hardware USB Serial Number (`USB\VID_04A9&PID_183A\<SERIAL>`), never by model name or static USB port number.
3. Resolve and verify the physical device to its current Windows printer queue using the 4-layer PnP hierarchy, `DEVPKEY_Device_ContainerId`, and `USBPRINT` port binding.
4. Provide an interactive Room Registration UI distinguishing **Currently Connected Devices (Live)** from **Previously Connected Devices Found in Windows PnP (Offline)**.
5. Automatically switch the Windows Default Printer via `SetDefaultPrinterW` when exactly one registered printer is physically present and verified, and verify the switch via `GetDefaultPrinterW`.
6. Strictly block automatic switching (`MULTIPLE_DEVICES_BLOCKED`) whenever two or more physical Canon PIXMA G2010 devices are connected simultaneously.
7. Display truthful status and notifications only after independent verification.
8. Maintain structured local diagnostic logs including Win32 error codes and before/after Default Printer state.
9. Provide safe configuration persistence, atomic writes, backup rotation, and corrupt-file quarantine recovery.
10. Operate cleanly from the Windows System Tray with single-instance foreground activation and optional per-user Windows startup integration.

### 2.3 Out of Scope for Phase 1 (`[DESIGN REQUIREMENT]`)

Unless separately authorized by the user in a future revision, Phase 1 MUST NOT implement:

- Cloud synchronization or external network calls.
- Multi-computer management or remote administration.
- Network printer discovery (WSD/IPP/TCP-IP).
- Automatic driver installation or firmware updates.
- Printer maintenance functions (nozzle check, head cleaning).
- Automatic fallback to another room or arbitrary default printer.
- Silent system or Windows Registry configuration changes.

---

## 3. Approved Technology Stack

| Item | Approved Decision | Evidence & Toolchain Status |
|---|---|---|
| **Language** | C# | `[DESIGN REQUIREMENT]` |
| **Framework** | `.NET 10 LTS` (`net10.0-windows`) | **`[VERIFIED]` Runtime / `[NOT YET TESTED]` SDK Build**: Host has `Microsoft.NETCore.App 10.0.10` and `Microsoft.WindowsDesktop.App 10.0.10` runtimes installed, **but `.NET 10 SDK` is NOT installed** (`C:\Program Files\dotnet\sdk` is absent). Installing `.NET 10 SDK` requires explicit **Gate 2** approval (`Finding H-01`). |
| **Desktop UI** | WPF (`<UseWPF>true</UseWPF>`) | `[DESIGN REQUIREMENT]` |
| **System Tray** | Windows Desktop Tray (`<UseWindowsForms>true</UseWindowsForms>` for `NotifyIcon` or Win32 `Shell_NotifyIconW`) | `[DESIGN REQUIREMENT]` Provided by the installed `Microsoft.WindowsDesktop.App` runtime without third-party NuGet packages. |
| **USB Event Detection** | Windows PnP Device Notifications (`RegisterDeviceNotificationW` / `WM_DEVICECHANGE`) | `[DESIGN REQUIREMENT]` Processed via a serialized background coordinator. |
| **PnP Enumeration API** | Win32 Configuration Manager (`CfgMgr32.dll`) behind `IPnpDeviceEnumerator` | `[DESIGN REQUIREMENT]` (`Finding M-02`) Uses `CM_Locate_DevNodeW`, `CM_Get_DevNode_Status`, `CM_Get_Parent`, `CM_Get_Child`, `CM_Get_Sibling`, `CM_Get_DevNode_PropertyW`. WMI may be used only if justified by a documented requirement. |
| **Physical Identity** | Hardware USB Serial Number from `USB\VID_04A9&PID_183A\<SERIAL>` | `[VERIFIED]` 6 unique factory hex serials observed in Phase 0 PnP history. |
| **Queue Resolution** | Live 4-layer PnP hierarchy + `ContainerId` + `USBPRINT` port + Spooler single-port match | `[VERIFIED]` structure in Phase 0; `[DESIGN REQUIREMENT]` for runtime enforcement. |
| **Default Printer API** | Win32 `SetDefaultPrinterW` & `GetDefaultPrinterW` (`winspool.drv`) | `[DESIGN REQUIREMENT]` Followed by bounded `SendMessageTimeoutW` (`500 ms`) or `SendNotifyMessageW` (`Finding M-03`). |
| **Configuration** | Local JSON (`%AppData%\SchoolPrinterAutoSwitch\printers.json`) | `[DESIGN REQUIREMENT]` Schema-versioned, atomic write, `.bak` backup, timestamped corrupt quarantine (`Finding L-01`). |
| **Logging** | Local structured logs (`%AppData%\SchoolPrinterAutoSwitch\logs\`) | `[DESIGN REQUIREMENT]` |
| **Multiple Canon Printers** | Block automatic switching (`MULTIPLE_DEVICES_BLOCKED`) | `[DESIGN REQUIREMENT]` |
| **Startup Integration** | Optional per-user startup (`HKCU\Software\Microsoft\Windows\CurrentVersion\Run`) | `[DESIGN REQUIREMENT]` User-controlled in UI; never modified silently. |

---

## 4. Phase 0 Hardware Evidence and Limitations

### 4.1 Verified Phase 0 Historical Evidence (`[VERIFIED]`)

From [SCHOOL-PRINTER-AUTO-SWITCH-HARDWARE-AUDIT-REPORT.md](file:///D:/SchoolPrinterAutoSwitch/SCHOOL-PRINTER-AUTO-SWITCH-HARDWARE-AUDIT-REPORT.md), read-only inspection on the host computer (`Microsoft Windows 11 Home Insider Preview`, Version `10.0.26320`, Build `26320`, 64-bit) established:

1. **Six (6) Distinct Physical Canon PIXMA G2010 Printers in Windows PnP History**:
   Each unit reports `VID_04A9&PID_183A` with a unique 6-character hexadecimal hardware serial number and maps across 4 PnP layers sharing a single `DEVPKEY_Device_ContainerId`:

   | Unit # | Hardware USB Serial | Root Composite `InstanceId` | `MI_01` Printing Support Child | `USBPRINT` Child Node | Historical Spooler Port | Windows Printer Queue Name | Shared `ContainerId` |
   |---:|---|---|---|---|---|---|---|
   | **1** | **`9FDE37`** | `USB\VID_04A9&PID_183A\9FDE37` | `USB\VID_04A9&PID_183A&MI_01\6&13E0CE75&1&0001` | `USBPRINT\CANONG2010_SERIES\7&4AC25E9&0&USB001` | `USB001` | `Canon ห้องป.2` | `{975CD6B2-057F-55D3-8634-9C9E89021321}` |
   | **2** | **`25473A`** | `USB\VID_04A9&PID_183A\25473A` | `USB\VID_04A9&PID_183A&MI_01\6&1752833&4&0001` | `USBPRINT\CANONG2010_SERIES\7&1AF27DEA&0&USB003` | `USB003` | `Canon G2010 series (Copy 1)` | `{DABBD10B-C026-5E67-9379-BAF6E08F3858}` |
   | **3** | **`2526DD`** | `USB\VID_04A9&PID_183A\2526DD` | `USB\VID_04A9&PID_183A&MI_01\6&59951B4&3&0001` | `USBPRINT\CANONG2010_SERIES\7&7F0A9E5&0&USB005` | `USB005` | `Canon G2010 series (Copy 2)` | `{427BBF6C-4BFD-518A-8495-DF83A71BA796}` |
   | **4** | **`B5F219`** | `USB\VID_04A9&PID_183A\B5F219` | `USB\VID_04A9&PID_183A&MI_01\6&ADE820A&3&0001` | `USBPRINT\CANONG2010_SERIES\7&2637270B&0&USB007` | `USB007` | `Canon G2010 series (Copy 3)` | `{0E18F30E-18EE-5CE3-9E85-B424948C8547}` |
   | **5** | **`252D1C`** | `USB\VID_04A9&PID_183A\252D1C` | `USB\VID_04A9&PID_183A&MI_01\6&2A3CFF9B&3&0001` | `USBPRINT\CANONG2010_SERIES\7&1A1AE5DD&0&USB008` | `USB008` | `Canon G2010 series` | `{7CD4548C-5801-5E8D-AFCE-6CE00F874E56}` |
   | **6** | **`B0098A`** | `USB\VID_04A9&PID_183A\B0098A` | `USB\VID_04A9&PID_183A&MI_01\6&35B09A4D&2&0001` | `USBPRINT\CANONG2010_SERIES\7&2885CFA0&0&USB010` | `USB010` | `Canon G2010 series (Copy 4)` | `{C37750F7-88DC-590C-AA0B-4A77CF43BF66}` |

2. **Host Windows Default Printer Mode (`[VERIFIED]`)**:
   - Read-only inspection of `HKCU\Software\Microsoft\Windows NT\CurrentVersion\Windows` on the host machine showed `LegacyDefaultPrinterMode = 1` and `Device = "Canon G2010 series (Copy 4),winspool,Ne10:"`.

### 4.2 Evidence Boundaries and Limitations

1. **Historical PnP Evidence vs. Live Runtime Verification (`[NOT YET TESTED]`)**:
   - All 6 Canon PIXMA G2010 units were disconnected (`Present = False`, `WorkOffline = True`) during Phase 0 inspection. Historical PnP records prove how Windows registered these 6 devices in the past, **but do not substitute for live physical plug/unplug runtime testing** (`Test Group C` at Gate 4).
2. **`USB00x` Ports Are Dynamic, Not Permanent (`[DESIGN REQUIREMENT]`)**:
   - Virtual ports (`USB001`, `USB003`, `USB005`, `USB007`, `USB008`, `USB010`) are dynamically allocated by `usbprint.sys`. They may change if drivers or queues are reinstalled or reconfigured. A stored `USB00x` port MUST NEVER be trusted as a permanent identifier without live runtime verification against the connected USB serial's active PnP hierarchy.
3. **OS Coverage Boundary (`[NOT YET TESTED]`)**:
   - Only the current host (`Windows 11 Home Insider Preview Build 26320`) has been inspected. Behavior on other Windows 10 and Windows 11 builds is an `[ASSUMPTION — REQUIRES VALIDATION]` until `Test Group D` is executed on target machines.
4. **Performance Benchmarks Not Yet Measured (`[NOT YET TESTED]`)**:
   - Any relative latency comparison between `CfgMgr32.dll` and WMI is architectural rationale only; actual execution timing on this host has not yet been benchmarked by application code.
5. **Timestamp & Provenance Note (`[VERIFIED]`)**:
   - The host system clock is set to November 2026 (`2026-11-19`), which is reflected in PnP timestamps (`2026-08-03` through `2026-11-19`) and file metadata.
   - Additionally, [SCHOOL-PRINTER-AUTO-SWITCH-HARDWARE-AUDIT-REPORT.md](file:///D:/SchoolPrinterAutoSwitch/SCHOOL-PRINTER-AUTO-SWITCH-HARDWARE-AUDIT-REPORT.md) records an internal header timestamp of `2026-11-19T15:58:00+07:00` with a filesystem `LastWriteTime` of `2026-11-19 16:02:06`, and [SCHOOL-PRINTER-AUTO-SWITCH-PHASE-1-INDEPENDENT-PLAN-REVIEW.md](file:///D:/SchoolPrinterAutoSwitch/SCHOOL-PRINTER-AUTO-SWITCH-PHASE-1-INDEPENDENT-PLAN-REVIEW.md) records an internal header timestamp of `2026-11-19T16:06:00+07:00` with a filesystem `LastWriteTime` of `2026-11-19 16:09:17`. Per integrity rules, those original reports have not been altered, and this delta is documented transparently as an evidence provenance note.

---

## 5. System Architecture

The application is structured into four strictly separated layers (`[DESIGN REQUIREMENT]`):

```mermaid
flowchart TD
    subgraph UI["1. Presentation Layer (WPF & System Tray)"]
        MW["MainStatusWindow"]
        RW["RoomRegistrationWindow (Live + Historical Offline)"]
        DW["DiagnosticsWindow"]
        TI["SystemTrayService (NotifyIcon + Balloon/Toast)"]
    end

    subgraph CORE["2. Domain & Application Core (Hardware-Independent)"]
        COORD["DeviceChangeCoordinator (Serialized Channel + Generation ID)"]
        SM["PrinterSwitchStateMachine (11 Explicit States)"]
        RES["PhysicalDeviceIdentityResolver"]
        REG["RoomRegistrationService"]
        SW["DefaultPrinterSwitchingService (DryRun Capable)"]
    end

    subgraph INFRA["3. Persistence & Observability Layer"]
        CFG["JsonConfigurationStore (Atomic Write + .bak + Quarantine)"]
        LOG["StructuredDiagnosticLogger"]
    end

    subgraph WIN32["4. Windows Integration Layer (Behind Interfaces)"]
        PNP["CfgMgr32PnpEnumerator : IPnpDeviceEnumerator"]
        SPOOL["WinSpoolGateway : IPrintSpoolerGateway"]
        NOTIF["Win32DeviceNotificationSink : IDeviceNotificationSink"]
        REGMON["RegistryPolicyInspector : IWindowsPrinterPolicyInspector (Read-Only)"]
    end

    NOTIF -->|"WM_DEVICECHANGE Signal"| COORD
    COORD -->|"Debounce 800ms / Max 2500ms + 6x500ms Retry"| RES
    RES --> PNP
    RES --> SPOOL
    COORD --> SM
    SM --> SW
    SW --> SPOOL
    SW --> REGMON
    REG --> CFG
    UI --> COORD
    UI --> REG
    CORE --> LOG
```

### Key Architectural Interfaces (`[DESIGN REQUIREMENT]`)

- `IPnpDeviceEnumerator`: Wraps `CfgMgr32.dll` devnode traversal and property retrieval (`DEVPKEY_Device_InstanceId`, `DEVPKEY_Device_Parent`, `DEVPKEY_Device_Children`, `DEVPKEY_Device_ContainerId`, `DEVPKEY_Device_HardwareIds`, devnode presence status) plus read-only `GUID_DEVINTERFACE_USBPRINT` port lookup.
- `IPrintSpoolerGateway`: Wraps `EnumPrintersW`, `GetDefaultPrinterW`, `SetDefaultPrinterW`, port inspection, and bounded `SendMessageTimeoutW` (`500 ms`) notification broadcast.
- `IWindowsPrinterPolicyInspector`: Performs strictly read-only checks of `HKCU\Software\Microsoft\Windows NT\CurrentVersion\Windows\LegacyDefaultPrinterMode`.
- `IRoomRegistryStore`: Manages schema-versioned `printers.json` persistence, atomic writes, backup rotation, and corrupt-file quarantine.

---

## 6. Work Packages (`WP-01` through `WP-10`)

### WP-01 — Project Foundation (`[DESIGN REQUIREMENT]`)

- **Target Framework**: `.NET 10 LTS` (`net10.0-windows`) with `<UseWPF>true</UseWPF>` and `<UseWindowsForms>true</UseWindowsForms>` (for native `NotifyIcon` support without third-party packages).
- **Toolchain Prerequisite (`Finding H-01`)**:
  - `.NET 10 SDK` is required for building and running automated tests.
  - Existing `.NET 10.0.10` Runtimes on the host do **not** provide the SDK compiler/CLI.
  - `.NET 10 SDK` installation MUST NOT occur until **Gate 2 (Development Approval)** is explicitly granted by the user.
- **Testability & Dry Run**:
  - Separate UI, core domain logic, and Win32 P/Invoke integration.
  - Provide a **Dry Run mode** (`IsDryRunEnabled`) that executes the full detection, resolution, and verification pipeline and logs the exact intended switch decision without calling `SetDefaultPrinterW`.

### WP-02 — USB Device Detection (`[DESIGN REQUIREMENT]`, `Finding H-02`)

- Register for window-message device notifications (`RegisterDeviceNotificationW` / `WM_DEVICECHANGE`) filtering Canon PIXMA G2010 (`VID_04A9`, `PID_183A`).
- The WPF `WndProc` hook MUST NOT execute PnP or Print Spooler calls directly on the UI thread; it must only post lightweight signals to the serialized background `DeviceChangeCoordinator`.
- Implement **generation-stamped cancellation** (`long DetectionGeneration`), an initial **`800 ms` debounce** (reset on new device events up to a **`2,500 ms` maximum debounce window**), and a **bounded PnP readiness retry loop** (**up to `6` attempts at `500 ms` intervals**) before failing resolution.
- Cancel in-flight resolution immediately if the device is removed or `DetectionGeneration` advances.

### WP-03 — Physical Device Identity Resolution (`[DESIGN REQUIREMENT]`, `Findings M-02, M-05`)

- Primary physical identity: `USB\VID_04A9&PID_183A\<SERIAL>` (root composite device).
- Primary PnP enumeration API: **`CfgMgr32.dll`** behind `IPnpDeviceEnumerator` (`CM_Locate_DevNodeW`, `CM_Get_DevNode_Status`, `CM_Get_Parent`, `CM_Get_Child`, `CM_Get_Sibling`, `CM_Get_DevNode_PropertyW`). WMI may only be used if a specific requirement is documented.
- Execute the 8-step live verification pipeline (Section 7).
- Reject synthetic/non-hardware instance IDs (containing `&` in the serial segment), model-name-only matches, stale `USB00x` assumptions, pooled multi-port queues (e.g., `"USB001,USB003"`), or inconsistent `ContainerId` chains as `IDENTITY_UNRESOLVED`.

### WP-04 — Room Registration UI (`[DESIGN REQUIREMENT]`, `Finding M-01`)

- Display two clearly separated lists/sections in the Registration UI:
  1. **Currently Connected Devices (Live)** — Physical Canon G2010 units with `Present == True` and verified live queue mapping.
  2. **Previously Connected Devices Found in Windows PnP (Offline)** — Historical Canon G2010 units discovered in Windows PnP (such as the 6 units from Phase 0), explicitly badged as **`Offline`**.
- Allow the user to pre-register a verified historical USB serial and assign or edit its room name with explicit confirmation.
- **Safety Invariant**: Historical/offline registration or presence alone MUST NEVER trigger automatic switching. Automatic switching requires current physical presence (`Present == True`) and live 4-layer identity + queue verification.
- Enforce 1-to-1 constraints: one USB Serial Number cannot be assigned to multiple rooms, and two USB Serial Numbers cannot share the same room name (case-insensitive). Never silently overwrite an existing registration.
- Support at least 10 (and up to 50+) registered printers.

### WP-05 — Automatic Default Printer Switching (`[DESIGN REQUIREMENT]`, `Findings H-02, H-03, M-03, M-05`)

- Execute switching only when all 8 safety preconditions in Section 10.1 hold.
- Immediately prior to calling `SetDefaultPrinterW`, perform a final check confirming that `DetectionGeneration` has not changed and the physical device is still `Present == True`.
- Read current Default Printer via `GetDefaultPrinterW`; if it already equals the verified target queue, skip `SetDefaultPrinterW` (no-op idempotency) and transition to `ACTIVE`.
- After calling `SetDefaultPrinterW`, independently verify the new Default Printer via `GetDefaultPrinterW`. Never report success based solely on `SetDefaultPrinterW` returning `true`.
- Broadcast `WM_SETTINGCHANGE` using `SendMessageTimeoutW` (`500 ms` timeout, `SMTO_ABORTIFHUNG | SMTO_NORMAL`) or `SendNotifyMessageW` — never blocking `SendMessageW(HWND_BROADCAST, ...)`.
- Read `HKCU\Software\Microsoft\Windows NT\CurrentVersion\Windows\LegacyDefaultPrinterMode` in a strictly read-only manner; if Windows automatic default-printer management is enabled (`0`), surface a clear warning in the UI and logs without modifying the Registry.

### WP-06 — Multiple Device Safety (`[DESIGN REQUIREMENT]`)

- Count unique physical Canon G2010 **root composite devices** (`USB\VID_04A9&PID_183A\<SERIAL>` with `Present == True`), never double-counting `MI_00`/`MI_01` interface child nodes.
- If $>1$ physical Canon G2010 device (registered or unregistered) is connected simultaneously:
  - Transition immediately to `MULTIPLE_DEVICES_BLOCKED`.
  - Make **zero** `SetDefaultPrinterW` calls (no first-device, last-device, or random fallback).
  - Notify the user clearly.
  - Resume automatic resolution only after a fresh PnP scan confirms exactly one physical Canon G2010 device remains connected.

### WP-07 — Disconnect and Error Handling (`[DESIGN REQUIREMENT]`, `Finding M-05`)

- When the active printer disconnects:
  - Increment `DetectionGeneration` and cancel all pending resolution/retry timers.
  - Retain the current Windows Default Printer (do not switch to any fallback queue).
  - Transition to `IDLE` (or re-evaluate if another device remains) and notify the user.
- Handle stopped or restarting Windows Print Spooler services (`RPC_S_SERVER_UNAVAILABLE` / Win32 error codes) without crashing; log the exact Win32 error code and transition to `SWITCH_FAILED` or `IDENTITY_UNRESOLVED`.

### WP-08 — System Tray and User Experience (`[DESIGN REQUIREMENT]`)

- Provide a System Tray icon (`NotifyIcon`) displaying current state, active room, and printer queue.
- Context menu items: **Open Main Window**, **Open Room Registration**, **View Diagnostics**, **Pause / Resume Automatic Switching**, and **Exit**.
- Never display a "Switched Successfully" notification unless `GetDefaultPrinterW` post-switch verification succeeded and the queue is not stuck in an offline error state.

### WP-09 — Configuration and Logging (`[DESIGN REQUIREMENT]`, `Finding L-01`)

- Configuration path: `%AppData%\SchoolPrinterAutoSwitch\printers.json`.
- Enforce schema versioning (`schemaVersion: 1`), normalized uppercase USB serial uniqueness, and case-insensitive room name uniqueness.
- Crash-safe atomic persistence: write to `printers.json.tmp` $\rightarrow$ flush to disk $\rightarrow$ read-back and validate JSON $\rightarrow$ preserve `printers.json.bak` $\rightarrow$ atomically replace `printers.json`.
- If `printers.json` is malformed on startup, quarantine it to `printers.corrupted.<yyyyMMdd-HHmmss>.json`, never silently overwrite it with an empty configuration, alert the user, and provide an explicit user-controlled restore from `printers.json.bak`.

### WP-10 — Startup and Lifecycle (`[DESIGN REQUIREMENT]`, `Finding L-02`)

- Use a named per-user Mutex (`Local\SchoolPrinterAutoSwitch_SingleInstance_Mutex`) and a named `EventWaitHandle` (`Local\SchoolPrinterAutoSwitch_ActivateWindow_Event`).
- When a second instance is started, signal the running instance to restore and focus its Main Window in the foreground, and inform the user rather than exiting silently.
- Optional, user-controlled per-user startup registration (`HKCU\Software\Microsoft\Windows\CurrentVersion\Run`).
- Cleanly unregister `RegisterDeviceNotificationW` handles and dispose the System Tray icon on app exit, user logout, or Windows shutdown.

---

## 7. USB PnP Identity and Queue Mapping

### 7.1 Primary Physical Identity Rules (`[DESIGN REQUIREMENT]`)

1. **Root Composite Pattern**: Only PnP device instances matching `^USB\\VID_04A9&PID_183A\\([^&\\]+)$` (case-insensitive) qualify as physical Canon PIXMA G2010 root composite devices.
2. **Synthesized Instance ID Rejection**: In Windows USB PnP, if a device fails to report a hardware `iSerialNumber` descriptor, the USB hub driver synthesizes an instance ID containing `&` (e.g., `USB\VID_04A9&PID_183A\6&13E0CE75&0&3`). Any third segment containing `&`, whitespace, or non-alphanumeric characters MUST be rejected as `IDENTITY_UNRESOLVED`.
3. **Child Node Exclusion from Physical Count**: Interface nodes (`USB\VID_04A9&PID_183A&MI_00\...` and `USB\VID_04A9&PID_183A&MI_01\...`) are children of the composite device and MUST NOT be counted as separate physical printers.

### 7.2 Eight-Step Live Verification Pipeline (`[DESIGN REQUIREMENT]`)

For a connected physical device `USB\VID_04A9&PID_183A\<SERIAL>`:

1. **Extract & Validate USB Serial**: Confirm `<SERIAL>` is alphanumeric (`4–32` chars, no `&`) and normalize to uppercase.
2. **Verify Live Physical Presence**: Query `CM_Get_DevNode_Status` via `IPnpDeviceEnumerator` and confirm `DN_STARTED` (`Present == True`) on the root devnode.
3. **Read Root `ContainerId`**: Read `DEVPKEY_Device_ContainerId` from the root devnode; reject if missing or empty GUID.
4. **Resolve `MI_01` Printing Support Child**: Traverse children (`CM_Get_Child` / `CM_Get_Sibling`) of the root devnode to find the active child matching `USB\VID_04A9&PID_183A&MI_01\*` with `Present == True` and matching `ContainerId`.
5. **Locate `USBPRINT` Child Node**: Traverse children of `MI_01` to locate the active `USBPRINT\CANONG2010_SERIES\*` devnode with `Present == True` and matching `ContainerId`.
6. **Resolve Current `USB00x` Virtual Port**:
   - Extract the port token from the `USBPRINT` instance suffix (`&USB00x`) **AND** corroborate against the read-only Registry key `HKLM\SYSTEM\CurrentControlSet\Control\DeviceClasses\{28d78fad-5a12-11d1-ae5b-0000f803a8c2}` (`DeviceInstance == MI_01` $\rightarrow$ `#\Device Parameters` $\rightarrow$ `Base Name` + `Port Number`).
   - If the two sources disagree or no port is found, abort with `IDENTITY_UNRESOLVED`.
7. **Resolve & Validate Windows Printer Queue (`Finding M-05`)**:
   - Query Windows Print Spooler queues (`IPrintSpoolerGateway`).
   - Filter queues whose `PortName` is an **exact single-port match** to the resolved `USB00x` port.
   - **Reject pooled/multi-port queues** (any queue whose `PortName` contains `,` or multiple ports).
   - Corroborate against the `SWD\PRINTENUM\{GUID}` child of the `USBPRINT` node (`DEVPKEY_Device_FriendlyName` == Queue Name and matching `ContainerId`).
   - If zero queues match, or if $>1$ queues are bound to the same `USB00x` port, abort with `IDENTITY_UNRESOLVED`.
8. **Verify Queue Readiness (`WorkOffline` Handling)**:
   - Check the queue's `WorkOffline` / `PrinterStatus` attributes.
   - If `WorkOffline == True` during initial enumeration, allow the bounded `RESOLVING` retry loop (Section 8) to wait for the Print Spooler to bring the queue online.
   - If the queue remains `WorkOffline == True` after all retry attempts, warn the user explicitly (`Queue is set to Work Offline in Windows`) and do not claim normal printer readiness.

---

## 8. Device Detection and Concurrency Strategy

### 8.1 Serialized Coordinator & Generation Stamping (`[DESIGN REQUIREMENT]`, `Finding H-02`)

```mermaid
sequenceDiagram
    participant OS as Windows PnP (WM_DEVICECHANGE)
    participant Wnd as WPF WndProc Hook
    participant Coord as DeviceChangeCoordinator
    participant Res as IdentityResolver (CfgMgr32 + Spooler)
    participant Sw as DefaultPrinterSwitcher

    OS->>Wnd: Burst of DBT_DEVICEARRIVAL / DEVNODES_CHANGED
    Wnd->>Coord: Enqueue Signal (Non-blocking)
    Note over Coord: Increment DetectionGeneration (Gen = N)<br/>Cancel Gen N-1 Token<br/>Start/Reset 800ms Debounce (Max 2500ms cap)
    Coord->>Res: Debounce Expired -> Enter RESOLVING (Gen = N)
    loop Up to 6 attempts at 500ms intervals
        Res->>Res: Query Present Root VID_04A9&PID_183A Devices
        alt 0 Devices Present
            Res-->>Coord: Transition -> IDLE
        else > 1 Devices Present
            Res-->>Coord: Transition -> MULTIPLE_DEVICES_BLOCKED
        else 1 Device Present, Hierarchy Still Enumerating / WorkOffline
            Res->>Res: Wait 500ms (Cancel immediately if Gen != N or Removed)
        else 1 Device Present & 4-Layer Hierarchy Verified
            Res-->>Coord: Return VerifiedDeviceQueueMapping (Gen = N)
        end
    end
    Coord->>Sw: Request Switch (Gen = N)
    Note over Sw: Final Pre-Switch Check:<br/>Verify Gen == CurrentGen AND Root Device Still Present
    Sw->>Sw: GetDefaultPrinterW -> SetDefaultPrinterW -> GetDefaultPrinterW
```

### 8.2 Mandatory Timing & Cancellation Parameters (`[DESIGN REQUIREMENT]`)

| Parameter | Required Value | Purpose |
|---|---|---|
| **Initial Debounce Delay** | `800 ms` | Absorbs rapid bursts of `WM_DEVICECHANGE` messages when a USB cable is plugged in. |
| **Debounce Reset Policy** | Reset on each new relevant `WM_DEVICECHANGE` | Waits for notification burst to quiet down. |
| **Maximum Debounce Cap** | `2,500 ms` | Guarantees resolution begins within `2.5 s` even if background PnP events continue firing. |
| **Bounded Readiness Retries** | Up to `6` attempts at `500 ms` intervals (`3,000 ms` max) | Allows `MI_01` $\rightarrow$ `USBPRINT` $\rightarrow$ `SWD\PRINTENUM` and Spooler `WorkOffline` state to finish settling. |
| **Generation Cancellation** | Atomic `Interlocked.Increment(ref _generation)` + `CancellationTokenSource` | Guarantees any in-flight resolution or retry from generation $N-1$ aborts immediately upon a generation $N$ event or device removal. |
| **Final Pre-Switch Gate** | Re-verify `gen == CurrentGeneration` and `IsDevicePresent(serial)` right before `SetDefaultPrinterW` | Prevents a race where a printer is unplugged microseconds before `SetDefaultPrinterW` executes. |

---

## 9. State Machine and Transition Rules

### 9.1 Application States (`[DESIGN REQUIREMENT]`)

| State | Meaning | Allowed `SetDefaultPrinterW` Calls |
|---|---|---:|
| **`IDLE`** | No physical Canon PIXMA G2010 printer connected | `0` |
| **`DEVICE_DETECTED`** | Canon G2010 notification received; debounce active | `0` |
| **`RESOLVING`** | Bounded 4-layer PnP identity, port, and queue verification in progress | `0` |
| **`READY`** | Exactly 1 registered physical printer and its usable queue are verified | `0` |
| **`SWITCHING`** | `SetDefaultPrinterW` call and `GetDefaultPrinterW` verification in progress | `1` (or `0` if already default / Dry Run) |
| **`ACTIVE`** | Intended Default Printer independently verified via `GetDefaultPrinterW` | `0` |
| **`UNKNOWN_DEVICE`** | Connected physical printer has a valid serial + queue, but is not registered to a room | `0` |
| **`IDENTITY_UNRESOLVED`** | Physical serial, 4-layer PnP hierarchy, `ContainerId`, or single-port queue mapping failed or is ambiguous | `0` |
| **`MULTIPLE_DEVICES_BLOCKED`** | Two or more physical Canon G2010 root devices are connected simultaneously | `0` |
| **`SWITCH_FAILED`** | Print Spooler unavailable, `SetDefaultPrinterW` failed, or `GetDefaultPrinterW` read-back did not match | `0` |
| **`PAUSED`** | Automatic switching paused by the user | `0` |

### 9.2 Explicit Transition Table (`[DESIGN REQUIREMENT]`, `Finding M-04`)

| Current State | Trigger / Event | Target State | Required Action |
|---|---|---|---|
| `IDLE` | USB arrival notification or startup scan detects $\ge 1$ Canon G2010 | `DEVICE_DETECTED` $\rightarrow$ `RESOLVING` | Increment generation, run debounce, start PnP evaluation. |
| `RESOLVING` | $0$ Canon G2010 root devices present (removed during resolution) | `IDLE` | Cancel current token, log removal, retain existing Default Printer. |
| `RESOLVING` | $> 1$ Canon G2010 root devices present | `MULTIPLE_DEVICES_BLOCKED` | Make `0` switch calls; notify user that multiple printers are connected. |
| `RESOLVING` | $1$ root device present, but serial invalid or PnP/queue mapping fails after 6 retries | `IDENTITY_UNRESOLVED` | Make `0` switch calls; log diagnostic reason and notify user. |
| `RESOLVING` | $1$ root device present, 4-layer mapping verified, serial NOT in `printers.json` | `UNKNOWN_DEVICE` | Make `0` switch calls; offer one-click Room Registration in UI. |
| **`UNKNOWN_DEVICE`** | **User registers the connected device in Room Registration UI and clicks Save** | **`RESOLVING`** | **Increment generation and run a fresh live PnP + queue validation before transitioning to `READY` $\rightarrow$ `SWITCHING` $\rightarrow$ `ACTIVE`. Never switch without re-validating.** |
| `RESOLVING` | $1$ root device present, 4-layer mapping verified, serial is registered | `READY` $\rightarrow$ `SWITCHING` | Verify generation & physical presence; execute switching procedure. |
| `SWITCHING` | Target queue already Default, OR `SetDefaultPrinterW` + `GetDefaultPrinterW` verified | `ACTIVE` | Broadcast `SendMessageTimeoutW` (`500 ms`), log before/after, notify user. |
| `SWITCHING` | Spooler error, `SetDefaultPrinterW` returns false, or `GetDefaultPrinterW` mismatch | `SWITCH_FAILED` | Record Win32 error code, alert user, never claim success. |
| `ACTIVE` / `READY` / `UNKNOWN_DEVICE` / `IDENTITY_UNRESOLVED` / `SWITCH_FAILED` | Connected device unplugged (`0` Canon G2010 remain) | `IDLE` | Cancel any pending tasks, keep last Windows Default Printer, notify disconnect. |
| `MULTIPLE_DEVICES_BLOCKED` | Device unplugged | `DEVICE_DETECTED` $\rightarrow$ `RESOLVING` | Increment generation, run fresh PnP scan; only proceed to `READY` if scan confirms exactly $1$ unambiguous device remains. |
| `Any State` | User clicks **Pause Automatic Switching** | `PAUSED` | Cancel pending resolution timers; ignore auto-switch triggers while paused. |
| **`PAUSED`** | **User clicks Resume Automatic Switching** | **`RESOLVING` (or `IDLE` if 0 devices)** | **Increment generation and perform a fresh live PnP scan immediately. Never trust stale pre-pause device state.** |
| `Any State` | Malformed `printers.json` detected on startup or reload | Quarantined state + `IDLE` / `UNKNOWN_DEVICE` | Quarantine corrupt file to `printers.corrupted.<timestamp>.json`, block switching from unverified config, prompt user for `.bak` recovery. |

---

## 10. Default Printer Switching Safety

### 10.1 Eight Mandatory Preconditions for Switching (`[DESIGN REQUIREMENT]`)

`DefaultPrinterSwitchingService` MUST refuse to call `SetDefaultPrinterW` unless **ALL 8** conditions hold simultaneously at the moment of switching:

1. **Single Device**: Exactly one physical Canon PIXMA G2010 root device (`USB\VID_04A9&PID_183A\<SERIAL>`) is currently `Present == True`.
2. **Valid Hardware Serial**: `<SERIAL>` is a verified hardware serial (no `&` synthetic ID).
3. **Registered Identity**: `<SERIAL>` exists in the validated room registry (`printers.json`) with an assigned room name.
4. **Verified 4-Layer Queue Mapping**: Root device $\rightarrow$ `MI_01` $\rightarrow$ `USBPRINT` (`USB00x`) $\rightarrow$ `SWD\PRINTENUM` share the same `ContainerId` and map to a single Windows printer queue on `USB00x`.
5. **Queue Usable**: The Windows Print Spooler service is running, the queue exists on an exact single port (`USB00x`, not pooled), is not pending deletion, and its `WorkOffline` status has been evaluated.
6. **Generation & Physical Presence Invariance**: The `DetectionGeneration` captured at the start of resolution still equals the current coordinator generation, and a final pre-switch `CM_Get_DevNode_Status` check confirms the physical root device is still present.
7. **Configuration Integrity**: The room registry loaded cleanly without unresolved corruption quarantine.
8. **Application State**: Automatic switching is not `PAUSED` and not in `MULTIPLE_DEVICES_BLOCKED`.

### 10.2 Switching Execution & Verification Procedure (`[DESIGN REQUIREMENT]`, `Findings H-03, M-03, M-05`)

1. **Read-Only Windows Policy Check (`Finding H-03`)**:
   - Inspect `HKCU\Software\Microsoft\Windows NT\CurrentVersion\Windows\LegacyDefaultPrinterMode` without modifying the Registry.
   - If the value is `0` (meaning `"Let Windows manage my default printer"` is enabled on that machine), record a warning in the log and display a prominent warning banner in the UI/notification explaining that Windows may override the default printer when printing to other queues.
2. **Read Current Default Printer**:
   - Call `GetDefaultPrinterW`. Record `DefaultPrinterBefore`.
3. **No-Op Optimization**:
   - If `string.Equals(DefaultPrinterBefore, verifiedQueueName, StringComparison.OrdinalIgnoreCase)`, do not call `SetDefaultPrinterW`. Record `SwitchResult = ALREADY_DEFAULT`, transition to `ACTIVE`, and notify.
4. **Execute Switch (or Dry Run)**:
   - If `IsDryRunEnabled == true`, log `[DRY RUN] Would call SetDefaultPrinterW("<verifiedQueueName>")` and transition to `ACTIVE (DRY RUN)`.
   - Otherwise, call `SetDefaultPrinterW(verifiedQueueName)`. If it returns `false`, capture `Marshal.GetLastWin32Error()`, transition to `SWITCH_FAILED`, and abort.
5. **Independent Post-Switch Verification**:
   - Call `GetDefaultPrinterW` again to read `DefaultPrinterAfter`.
   - Confirm `string.Equals(DefaultPrinterAfter, verifiedQueueName, StringComparison.OrdinalIgnoreCase)`.
   - If `DefaultPrinterAfter` does not match, transition to `SWITCH_FAILED` and never report success.
6. **Safe Non-Blocking Broadcast (`Finding M-03`)**:
   - Notify desktop applications of the change using `SendMessageTimeoutW(HWND_BROADCAST, WM_SETTINGCHANGE, 0, "windows", SMTO_ABORTIFHUNG | SMTO_NORMAL, 500, out _)` (500 ms bounded timeout) or `SendNotifyMessageW`.
   - **Never** use blocking `SendMessageW(HWND_BROADCAST, ...)`, which can hang the application if any background window on the desktop is unresponsive.

---

## 11. Registration UI Requirements

### 11.1 Live vs. Historical PnP Device Presentation (`[DESIGN REQUIREMENT]`, `Finding M-01`)

The Room Registration Window (`WP-04`) MUST display two distinct categories of physical Canon PIXMA G2010 hardware discovered via `IPnpDeviceEnumerator`:

1. **Currently Connected Devices (Live)**:
   - Physical units where `Present == True`.
   - Shows live `UsbSerial`, live verified `USB00x` port, live resolved Windows Queue Name, `ContainerId`, and current Room assignment (or `Unregistered`).
2. **Previously Connected Devices Found in Windows PnP (Offline)**:
   - Physical units present in the Windows PnP database with `Present == False` (such as the 6 historical serials `9FDE37`, `25473A`, `2526DD`, `B5F219`, `252D1C`, `B0098A` observed in Phase 0).
   - Must display an explicit visual badge: **`OFFLINE (Historical Windows PnP Record)`**.
   - Shows `UsbSerial`, `LastHistoricalPort`, `LastHistoricalQueueName`, and `LastArrivalDate` (if available).

### 11.2 Registration Rules & Safeguards (`[DESIGN REQUIREMENT]`)

- **Pre-Registration Allowed, Auto-Switch Forbidden When Offline**: The user may register or edit the room name for an `OFFLINE` historical PnP serial so all 6 existing classroom printers can be labeled without carrying every physical printer to the desk first. However, an offline device MUST NEVER trigger `SetDefaultPrinterW`; when that physical printer is later connected, it must pass the full 8-step live verification pipeline before switching.
- **Connected Unknown Device Registration (`Finding M-04`)**: When a currently connected `UNKNOWN_DEVICE` is registered by the user, saving the registration immediately triggers a fresh `RESOLVING` cycle (with a new generation ID) to validate live presence and queue mapping before switching.
- **Uniqueness Constraints**:
  - `1 UsbSerial` $\leftrightarrow$ `1 RoomName`.
  - Duplicate `UsbSerial` registration is blocked.
  - Duplicate `RoomName` registration (trimmed, case-insensitive) across two different serials is blocked.
  - Editing an existing registration requires explicit user confirmation (no silent overwrites).
  - Deleting a registration requires an explicit confirmation dialog.

---

## 12. Configuration and Recovery

### 12.1 Schema (`%AppData%\SchoolPrinterAutoSwitch\printers.json`) (`[DESIGN REQUIREMENT]`, `Finding L-01`)

```json
{
  "schemaVersion": 1,
  "updatedAtUtc": "2026-11-19T09:15:00Z",
  "registrations": [
    {
      "usbSerial": "9FDE37",
      "roomName": "ห้อง ป.2",
      "lastVerifiedQueueName": "Canon ห้องป.2",
      "lastVerifiedPort": "USB001",
      "containerId": "975cd6b2-057f-55d3-8634-9c9e89021321",
      "registeredAtUtc": "2026-11-19T09:15:00Z",
      "lastSeenUtc": "2026-11-19T07:19:39Z"
    }
  ]
}
```

### 12.2 Atomic Write, Backup, and Quarantine Protocol (`[DESIGN REQUIREMENT]`, `Finding L-01`)

1. **Validation**: Before saving, verify `schemaVersion == 1`, non-empty normalized uppercase alphanumeric `usbSerial`, non-empty trimmed `roomName`, zero duplicate `usbSerial` values (case-insensitive), and zero duplicate `roomName` values (case-insensitive).
2. **Temporary Write & Flush**: Serialize to `printers.json.tmp` and flush to physical storage (`FileStream.Flush(flushToDisk: true)`).
3. **Read-Back Verification**: Open and deserialize `printers.json.tmp` to verify the written payload is valid JSON and matches the expected registration count.
4. **Backup Preservation**: If a valid `printers.json` exists, copy it to `printers.json.bak` (`overwrite: true`) before replacing `printers.json` with `printers.json.tmp`.
5. **Corrupt Configuration Quarantine**:
   - If `printers.json` fails JSON parsing or schema validation on startup or reload:
     - **Never silently overwrite or erase the file.**
     - Move/copy the corrupted file to a deterministic timestamped quarantine filename:
       `printers.corrupted.<yyyyMMdd-HHmmss>.json`
     - Log the exact parse/validation error.
     - Surface a Configuration Error banner in the UI with a user-controlled **"Restore from Backup (`printers.json.bak`)"** button.

---

## 13. Logging and Diagnostics

### 13.1 Structured Log Requirements (`[DESIGN REQUIREMENT]`)

Logs are written to `%AppData%\SchoolPrinterAutoSwitch\logs\app-<yyyyMMdd>.log` (JSON Lines or structured key-value records) and include:

- ISO-8601 UTC and local timestamp.
- `DetectionGeneration` ID.
- Event type (`USB_ARRIVAL`, `USB_REMOVAL`, `PNP_RESOLVE_ATTEMPT`, `STATE_TRANSITION`, `SWITCH_ATTEMPT`, `SWITCH_VERIFIED`, `CONFIG_SAVED`, `CONFIG_QUARANTINED`, `POLICY_WARNING`, `SPOOLER_ERROR`).
- Detected `UsbSerial` (or raw `InstanceId` when serial validation fails).
- 4-layer PnP resolution evidence (`RootInstanceId`, `Mi01InstanceId`, `UsbPrintInstanceId`, `PrintQueueInstanceId`, `ContainerId`, `ResolvedPort`, `ResolvedQueueName`, `QueueWorkOffline`).
- Room mapping (`RoomName` or `UNREGISTERED`).
- `DefaultPrinterBefore` and `DefaultPrinterAfter` (from independent `GetDefaultPrinterW` calls).
- Win32 error codes (`Marshal.GetLastWin32Error()`) on any PnP or Spooler failure.
- Truthfulness rule: Logs MUST NEVER record a switch as successful unless post-switch `GetDefaultPrinterW` verification matched.

---

## 14. Acceptance Criteria (`AC-01` through `AC-14`)

Each acceptance criterion defines an objective **Test Condition**, **Expected Result**, **Observable Verification Method**, and **Explicit Failure Behavior** (`[DESIGN REQUIREMENT]`).

### AC-01 — Project Integrity & Toolchain Gate (`Finding H-01`)
- **Test Condition**: Build the solution and test project using the approved `.NET 10 SDK` (after Gate 2 authorization) and launch the application in Dry Run mode.
- **Expected Result**: `dotnet build -c Release` and `dotnet test` succeed with `0` errors; UI, domain core, and Win32 integration are separated into distinct namespaces/modules; zero unrelated system files are modified.
- **Observable Verification Method**: Inspect CLI exit code (`0`), assembly output, and architectural dependency tests confirming UI classes do not directly invoke `CfgMgr32.dll` or `winspool.drv`.
- **Explicit Failure Behavior**: Build fails cleanly if `.NET 10 SDK` is missing; application refuses to perform live switches when started in Dry Run mode.

### AC-02 — Physical Device Identification (`Section 4.1`)
- **Test Condition**: Evaluate the 6 real Phase 0 PnP device records (`9FDE37`, `25473A`, `2526DD`, `B5F219`, `252D1C`, `B0098A`), 4 additional valid synthetic Canon G2010 records (10 total), a model-name-only record, and a Windows hub-synthesized `&`-serial record (`USB\VID_04A9&PID_183A\6&13E0CE75&0&3`).
- **Expected Result**: All 10 valid hardware serials are extracted accurately; the model-name-only record and the `&`-synthesized record are rejected as `IDENTITY_UNRESOLVED`; `MI_00`/`MI_01` children are not counted as separate root printers.
- **Observable Verification Method**: Automated unit tests in Test Group A asserting `IdentityResolutionResult` and `0` calls to `SetDefaultPrinterW` for invalid records.
- **Explicit Failure Behavior**: Returns `IDENTITY_UNRESOLVED`, logs the rejected `InstanceId`, and makes `0` `SetDefaultPrinterW` calls.

### AC-03 — 4-Layer Queue & Port Mapping (`Findings M-02, M-05`)
- **Test Condition**: Resolve a connected USB serial across the 4-layer hierarchy (`Root` $\rightarrow$ `MI_01` $\rightarrow$ `USBPRINT` $\rightarrow$ `SWD\PRINTENUM`) under: (a) valid single-port match (`USB001` $\rightarrow$ `Canon ห้องป.2`), (b) dynamic port change (`9FDE37` moved from `USB001` to `USB009`), (c) `ContainerId` mismatch, (d) pooled multi-port queue (`"USB001,USB003"`), and (e) two Canon queues sharing `USB001`.
- **Expected Result**: Cases (a) and (b) resolve the live queue accurately (ignoring stale stored port `USB001` in case b); cases (c), (d), and (e) are rejected as `IDENTITY_UNRESOLVED`.
- **Observable Verification Method**: Automated unit/integration tests using mocked `IPnpDeviceEnumerator` and `IPrintSpoolerGateway`.
- **Explicit Failure Behavior**: Transitions to `IDENTITY_UNRESOLVED`, logs the specific conflict (pooled port / `ContainerId` mismatch / duplicate port binding), and makes `0` `SetDefaultPrinterW` calls.

### AC-04 — Live & Historical Room Registration (`Finding M-01`)
- **Test Condition**: Populate 6 offline historical PnP printers and 1 live connected printer; register up to 10 rooms; attempt duplicate serial registration, duplicate room name registration (different case), and unconfirmed overwrite; verify offline historical registration does not trigger switching.
- **Expected Result**: UI badges historical devices as `OFFLINE`; all 10 registrations persist across restart; duplicate serials and duplicate room names are rejected; registering an `OFFLINE` device makes `0` calls to `SetDefaultPrinterW`; registering a `LIVE` connected `UNKNOWN_DEVICE` triggers fresh `RESOLVING` validation before switching.
- **Observable Verification Method**: Automated registration service tests and UI view-model tests verifying state transitions and `SetDefaultPrinterW` call count.
- **Explicit Failure Behavior**: Blocks invalid registration save with a descriptive validation error and preserves existing configuration untouched.

### AC-05 — Automatic Switching & Independent Verification
- **Test Condition**: Simulate connection of 1 registered, live-verified physical printer when: (a) another printer is currently Default, (b) the target queue is already Default, and (c) `SetDefaultPrinterW` returns `true` but subsequent `GetDefaultPrinterW` returns the old default printer.
- **Expected Result**: Case (a) calls `SetDefaultPrinterW` once, verifies via `GetDefaultPrinterW`, and enters `ACTIVE`; case (b) makes `0` `SetDefaultPrinterW` calls and enters `ACTIVE`; case (c) detects verification mismatch and enters `SWITCH_FAILED`.
- **Observable Verification Method**: Integration tests asserting mock `IPrintSpoolerGateway` call counts, final state machine state, and notification payload.
- **Explicit Failure Behavior**: Enters `SWITCH_FAILED`, logs before/after queue names, and displays a failure notification rather than a false success message.

### AC-06 — Multiple Device Safety (`Section 4.2`)
- **Test Condition**: Simulate 2 or more physical Canon G2010 root devices (`Present == True`) connected simultaneously (both registered, or 1 registered + 1 unregistered), followed by disconnecting one device.
- **Expected Result**: Immediately enters `MULTIPLE_DEVICES_BLOCKED` and makes `0` `SetDefaultPrinterW` calls while $\ge 2$ devices are present. Upon removal of the second device, triggers a fresh PnP scan and resolves the remaining single device.
- **Observable Verification Method**: Integration test verifying state transitions (`MULTIPLE_DEVICES_BLOCKED` $\rightarrow$ `RESOLVING` $\rightarrow$ `ACTIVE`) and asserting `SetDefaultPrinterW` call count is `0` during the multi-device window.
- **Explicit Failure Behavior**: Refuses all automatic switching until a fresh scan proves total physical root device count equals `1`.

### AC-07 — Disconnect & Mid-Resolution Cancellation (`Finding H-02`)
- **Test Condition**: Disconnect the active printer: (a) during the `800 ms` debounce window, (b) during the `6 x 500 ms` `RESOLVING` retry loop, and (c) while in `ACTIVE` state.
- **Expected Result**: In-flight resolution tasks are canceled via `DetectionGeneration` token; `0` `SetDefaultPrinterW` calls are made; the Windows Default Printer remains unchanged; state transitions cleanly to `IDLE`.
- **Observable Verification Method**: Concurrency integration tests injecting removal signals at each stage and asserting `SetDefaultPrinterW` call count is `0`.
- **Explicit Failure Behavior**: Stale generation tasks abort immediately at the pre-switch generation gate without touching the Print Spooler.

### AC-08 — System Tray & Single-Instance Lifecycle (`Finding L-02`)
- **Test Condition**: Start the application in System Tray mode; launch a second process instance; test Pause/Resume toggle from Tray; exit application.
- **Expected Result**: Second instance signals the first instance via `EventWaitHandle` to bring the Main Window to the foreground and exits cleanly with user feedback; Pause transitions to `PAUSED`; Resume triggers a fresh PnP scan; Exit unregisters device notifications and disposes the tray icon.
- **Observable Verification Method**: Lifecycle integration test verifying mutex acquisition, cross-process event signaling, and `PAUSED` $\rightarrow$ `RESOLVING` fresh scan invocation.
- **Explicit Failure Behavior**: If mutex is already held, second instance never initializes duplicate `WM_DEVICECHANGE` hooks or duplicate tray icons.

### AC-09 — Asynchronous Enumeration & Debounce Resilience (`Finding H-02`)
- **Test Condition**: Fire a burst of 8 `WM_DEVICECHANGE` events over `1,200 ms` where `MI_01` and `USBPRINT` become ready only on retry attempt #3 (`1,500 ms` after debounce).
- **Expected Result**: Coordinator debounces the burst (`800 ms` reset, capped at `2,500 ms`), retries PnP hierarchy resolution at `500 ms` intervals, succeeds on attempt #3, and switches once.
- **Observable Verification Method**: Deterministic fake-clock / scheduler unit test verifying debounce cap (`2,500 ms`), retry interval (`500 ms`, max `6` attempts), and single switch execution.
- **Explicit Failure Behavior**: If hierarchy is still incomplete after attempt #6, transitions to `IDENTITY_UNRESOLVED` and makes `0` switch calls.

### AC-10 — Security, Read-Only Registry Policy Warning & Permission Boundaries (`Finding H-03`)
- **Test Condition**: Run the application as a standard user (`asInvoker`) when `LegacyDefaultPrinterMode` is `0` vs. `1`.
- **Expected Result**: When `LegacyDefaultPrinterMode == 0`, application logs and displays a clear warning that Windows automatic default-printer management is enabled, while making **zero Registry writes** to `LegacyDefaultPrinterMode`. Zero external network requests are made.
- **Observable Verification Method**: Unit test with mock `IWindowsPrinterPolicyInspector` verifying warning emission and asserting zero Registry write calls; manifest inspection for `asInvoker`.
- **Explicit Failure Behavior**: Never attempts to write to `HKLM` or `HKCU\...\Windows\LegacyDefaultPrinterMode`.

### AC-11 — Configuration Atomic Persistence & Corrupt Quarantine (`Finding L-01`)
- **Test Condition**: (a) Save 10 registrations and simulate an interrupted write on `.tmp`; (b) start application with a truncated/corrupted `printers.json` while a valid `printers.json.bak` exists.
- **Expected Result**: In (a), the existing `printers.json` remains intact. In (b), the malformed `printers.json` is quarantined to `printers.corrupted.<yyyyMMdd-HHmmss>.json`, registrations are NOT silently wiped to empty, and user-triggered restoration from `printers.json.bak` recovers all 10 registrations.
- **Observable Verification Method**: Filesystem integration test using a temporary directory verifying `.tmp`, `.bak`, and `.corrupted.<timestamp>.json` files.
- **Explicit Failure Behavior**: Blocks silent overwrite of corrupted config and preserves both the quarantined file and `.bak`.

### AC-12 — Print Spooler Fault & Offline Queue Safety (`Finding M-05`)
- **Test Condition**: Simulate: (a) Print Spooler stopped (`RPC_S_SERVER_UNAVAILABLE` = `1722`), and (b) queue permanently marked `WorkOffline = True` after all 6 retry attempts.
- **Expected Result**: In (a), catches error without crashing, logs Win32 error `1722`, transitions to `SWITCH_FAILED`, and makes no arbitrary fallback switch. In (b), surfaces an explicit offline queue warning and does not claim normal printer readiness.
- **Observable Verification Method**: Integration test with fault-injecting `IPrintSpoolerGateway`.
- **Explicit Failure Behavior**: Transitions to `SWITCH_FAILED` / warning state with logged Win32 error code; zero unhandled exceptions.

### AC-13 — Non-Blocking Broadcast Safety (`Finding M-03`)
- **Test Condition**: Verify the Win32 broadcast call following a successful `SetDefaultPrinterW`.
- **Expected Result**: Invokes `SendMessageTimeoutW` with a `500 ms` timeout and `SMTO_ABORTIFHUNG` (or `SendNotifyMessageW`), never blocking `SendMessageW(HWND_BROADCAST, ...)`.
- **Observable Verification Method**: Code inspection and unit test of `IPrintSpoolerGateway` P/Invoke wrapper parameters.
- **Explicit Failure Behavior**: If broadcast times out after `500 ms`, logs a non-fatal warning and completes the switch state transition without hanging.

### AC-14 — Live Physical Hardware Acceptance (`Test Group C` — Gate 4 Only, `[NOT YET TESTED]`)
- **Test Condition**: With explicit user authorization at Gate 4, physically connect each available Canon PIXMA G2010 printer one at a time across at least two different physical USB ports, plus a dual-printer simultaneous connection test.
- **Expected Result**: Each physical printer is identified by its true hardware USB serial, resolves its queue regardless of which USB port is used, switches the Default Printer accurately, retains the Default Printer on disconnect, and blocks switching when two physical printers are connected simultaneously.
- **Observable Verification Method**: User-witnessed live hardware test log and `Get-CimInstance Win32_Printer` read-back recorded in the Gate 4 Hardware Testing Report.
- **Explicit Failure Behavior**: Any misidentification or unverified switch fails Gate 4 and blocks release.

---

## 15. Testing Strategy

Testing is strictly divided into **Hardware-Free Automated Tests (Gate 3)** and **User-Authorized Live Physical Hardware Tests (Gate 4)** (`[DESIGN REQUIREMENT]`, `Section 4.5`).

| Test Group | Execution Gate | Hardware Required? | Scope & Rules |
|---|---|---|---|
| **Test Group A — Unit Tests** | Gate 3 | **NO** | Tests serial parsing, `&`-synthetic ID rejection, 4-layer PnP tree matching, `ContainerId` validation, pooled port rejection, state machine transitions (`M-04`), debounce/retry scheduler (`H-02`), and config schema validation (`L-01`). |
| **Test Group B — Integration Tests** | Gate 3 | **NO** | Uses mocked `IPnpDeviceEnumerator`, `IPrintSpoolerGateway`, and temporary filesystem directories to test full end-to-end arrival/removal flows, generation cancellation, `LegacyDefaultPrinterMode` warnings (`H-03`), Spooler error `1722` handling (`M-05`), and `.corrupted.<timestamp>.json` quarantine (`L-01`). **Must never modify the real host Default Printer.** |
| **Test Group C — Physical Hardware Tests** | **Gate 4 (Requires Explicit User Approval)** | **YES** | Live plug/unplug testing of physical Canon PIXMA G2010 units across multiple USB ports and simultaneous multi-printer blocking. **Never claim Group A/B results or Phase 0 historical PnP data as Group C completion.** |
| **Test Group D — Windows 10/11 Compatibility** | Gate 4 / Gate 5 | **Target OS Hosts** | Verification on actual Windows 10 and Windows 11 machines. Compatibility must only be reported as verified for OS builds actually tested. |

---

## 16. Findings Traceability Matrix (`H-01` through `L-02`)

Every finding from [SCHOOL-PRINTER-AUTO-SWITCH-PHASE-1-INDEPENDENT-PLAN-REVIEW.md](file:///D:/SchoolPrinterAutoSwitch/SCHOOL-PRINTER-AUTO-SWITCH-PHASE-1-INDEPENDENT-PLAN-REVIEW.md) is closed in Version 1.1 as mapped below:

| Finding ID | Severity | Finding Title | Closed in Plan Sections | Verifying Acceptance Criteria | Closure Status |
|---|---|---|---|---|---|
| **H-01** | **HIGH** | `.NET 10 SDK` Not Yet Installed on Host (Runtime $\ne$ SDK; Gate 2 prerequisite) | Sections 3, 6 (`WP-01`), 18.1 (`Gate 2`), 18 | `AC-01` | **CLOSED IN V1.1** |
| **H-02** | **HIGH** | Multi-Layer USB PnP Enumeration Asynchrony (`800 ms` debounce, `2,500 ms` cap, `6 x 500 ms` retry, generation cancellation, pre-switch check) | Sections 6 (`WP-02`, `WP-05`), 8.1, 8.2, 10.1 | `AC-07`, `AC-09` | **CLOSED IN V1.1** |
| **H-03** | **HIGH** | Windows Default Printer Management (`LegacyDefaultPrinterMode` read-only check & warning, zero Registry modification) | Sections 4.1, 5, 6 (`WP-05`), 10.2 | `AC-10` | **CLOSED IN V1.1** |
| **M-01** | **MEDIUM** | Historical PnP Registration (Live vs. Offline UI distinction, pre-registration allowed, auto-switch blocked when offline) | Sections 2.2, 6 (`WP-04`), 11.1, 11.2 | `AC-04` | **CLOSED IN V1.1** |
| **M-02** | **MEDIUM** | PnP Enumeration API (`CfgMgr32.dll` primary via `IPnpDeviceEnumerator`, no unmeasured benchmark claims) | Sections 3, 4.2, 5, 6 (`WP-03`), 7.2 | `AC-01`, `AC-03` | **CLOSED IN V1.1** |
| **M-03** | **MEDIUM** | Safe Windows Message Broadcasting (`SendMessageTimeoutW` `500 ms` or `SendNotifyMessageW`; never blocking `SendMessageW(HWND_BROADCAST)`) | Sections 3, 5, 6 (`WP-05`), 10.2 | `AC-13` | **CLOSED IN V1.1** |
| **M-04** | **MEDIUM** | State Machine Transitions (Connected `UNKNOWN_DEVICE` registration re-validation, `PAUSED` resume fresh scan, multi-device, disconnect, Spooler/config faults) | Sections 9.1, 9.2, 11.2 | `AC-04`, `AC-06`, `AC-07`, `AC-08` | **CLOSED IN V1.1** |
| **M-05** | **MEDIUM** | Print Spooler & Port Validation (Reject pooled ports, single-port match, delayed `WorkOffline` warning, Spooler RPC fault handling, Win32 error logging) | Sections 6 (`WP-03`, `WP-05`, `WP-07`), 7.2, 10.1, 13.1 | `AC-03`, `AC-12` | **CLOSED IN V1.1** |
| **L-01** | **LOW** | Configuration Recovery (Schema version, unique normalized serials & case-insensitive rooms, `.tmp` flush + read-back, `.bak`, `printers.corrupted.<timestamp>.json` quarantine, user restore) | Sections 6 (`WP-09`), 9.2, 12.1, 12.2 | `AC-11` | **CLOSED IN V1.1** |
| **L-02** | **LOW** | Single-Instance UX (Named Mutex + IPC signal to bring running instance Main Window to foreground; no silent exit) | Sections 6 (`WP-10`), 14 (`AC-08`) | `AC-08` | **CLOSED IN V1.1** |

---

## 17. Risks and Mitigations

| Risk ID | Risk Description | Evidence Status | Mitigation in V1.1 Plan |
|---|---|---|---|
| **R-01** | Windows reassigns `USB00x` virtual port after driver update or port reset. | `[ASSUMPTION — REQUIRES VALIDATION]` | Never trust stored `USB00x` port alone; dynamically resolve `USB\VID_04A9&PID_183A\<SERIAL>` $\rightarrow$ `MI_01` $\rightarrow$ `USBPRINT` port at runtime (`WP-03`, `AC-03`). |
| **R-02** | Teacher connects two Canon G2010 printers at once. | `[DESIGN REQUIREMENT]` | Count present root composite devices; enter `MULTIPLE_DEVICES_BLOCKED` and make `0` switch calls (`WP-06`, `AC-06`). |
| **R-03** | Windows `"Let Windows manage my default printer"` (`LegacyDefaultPrinterMode = 0`) overrides default printer on another school PC. | `[VERIFIED]` (`1` on host; `0` default on fresh Windows profiles) | Read-only check on startup and before switching; surface explicit UI warning without modifying Registry (`H-03`, `AC-10`). |
| **R-04** | Slow PnP child enumeration or slow Spooler `WorkOffline` clearing on older PCs. | `[ASSUMPTION — REQUIRES VALIDATION]` | `800 ms` debounce (`2,500 ms` cap) + `6 x 500 ms` staged readiness retries with generation-stamped cancellation (`H-02`, `AC-09`). |
| **R-05** | Power loss or crash during `printers.json` save corrupts registration data. | `[DESIGN REQUIREMENT]` | Write-through to `.tmp`, read-back verification, `.bak` rotation, and timestamped quarantine recovery (`L-01`, `AC-11`). |

---

## 18. Release Gates and Explicit Authorization Status

### 18.1 Mandatory Release Gates (`[DESIGN REQUIREMENT]`)

1. **Gate 1 — Architecture & Plan V1.1 Approval**: User reviews and approves this Version 1.1 Implementation Plan & Acceptance Criteria.
2. **Gate 2 — Development & SDK Installation Approval**: User explicitly authorizes installing `.NET 10 SDK` and creating C# solution/source files.
3. **Gate 3 — Automated Test Approval**: User reviews hardware-free Unit (`Test Group A`) and Integration (`Test Group B`) test results.
4. **Gate 4 — Physical Hardware Test Approval**: User authorizes and participates in live physical printer detection and Default Printer switching tests (`Test Group C`).
5. **Gate 5 — Release Approval**: User approves packaging, Thai user manual, and final executable distribution.

*No gate may be skipped or combined without explicit user authorization.*

### 18.2 Current Authorization Status

| Activity | Current Authorization Status |
|---|---|
| **Phase 1 Plan V1.1 Documentation Update** | **AUTHORIZED (COMPLETED)** |
| **Gate 1 — Architecture Approval** | **PENDING USER REVIEW** |
| **Gate 2 — Source Code & Project Creation** | **NOT AUTHORIZED** |
| **Gate 2 — `.NET 10 SDK` Installation** | **NOT AUTHORIZED** |
| **Windows Registry / Printer Configuration Changes** | **NOT AUTHORIZED** |
| **Gate 4 — Physical Printer Testing** | **NOT AUTHORIZED** |
| **Gate 5 — Production Deployment** | **NOT AUTHORIZED** |

