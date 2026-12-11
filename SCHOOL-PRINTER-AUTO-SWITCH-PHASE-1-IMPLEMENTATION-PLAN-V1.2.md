# SCHOOL PRINTER AUTO SWITCH — PHASE 1 IMPLEMENTATION PLAN & ACCEPTANCE CRITERIA (VERSION 1.2)

- **Document Title:** School Printer Auto Switch — Phase 1 Implementation Plan & Acceptance Criteria
- **Version:** 1.2 (Consolidated Safety Revision)
- **Status:** PLANNING — PENDING USER APPROVAL (`Gate 1: PENDING USER DECISION` | `Gate 2: NOT AUTHORIZED`)
- **Project Directory:** `D:\SchoolPrinterAutoSwitch`
- **Deliverable Filename:** `SCHOOL-PRINTER-AUTO-SWITCH-PHASE-1-IMPLEMENTATION-PLAN-V1.2.md`
- **Target OS:** Windows 10 / Windows 11 (64-bit)
- **Target Printer Model:** Canon PIXMA G2010 (`USB\VID_04A9&PID_183A`)
- **Expected Physical Fleet:** 5–10 physical Canon PIXMA G2010 printers connected via USB one at a time
- **Historical Baseline Artifacts (Preserved Untouched):**
  1. [SCHOOL-PRINTER-AUTO-SWITCH-HARDWARE-AUDIT-REPORT.md](file:///D:/SchoolPrinterAutoSwitch/SCHOOL-PRINTER-AUTO-SWITCH-HARDWARE-AUDIT-REPORT.md) (`21,095` bytes, SHA-256: `90DBD1E3B70A79D585B9BD100E75F03ABE34B208966639137AAEA3EC32D4D7FE`)
  2. [SCHOOL-PRINTER-AUTO-SWITCH-PHASE-1-INDEPENDENT-PLAN-REVIEW.md](file:///D:/SchoolPrinterAutoSwitch/SCHOOL-PRINTER-AUTO-SWITCH-PHASE-1-INDEPENDENT-PLAN-REVIEW.md) (`26,061` bytes, SHA-256: `54555BCDD1B91843DE9A4B20E5DD0935E69C791B6A9B011D3DEC48866EB75213`)
  3. [SCHOOL-PRINTER-AUTO-SWITCH-PHASE-1-IMPLEMENTATION-PLAN.md](file:///D:/SchoolPrinterAutoSwitch/SCHOOL-PRINTER-AUTO-SWITCH-PHASE-1-IMPLEMENTATION-PLAN.md) (`61,765` bytes, SHA-256: `8D13D651138BF65A84CAA061BD8D5A1BEA9EF0953C7CB029199558A2BA415669`)
  4. [SCHOOL-PRINTER-AUTO-SWITCH-PHASE-1-V1.1-VERIFICATION-REPORT.md](file:///D:/SchoolPrinterAutoSwitch/SCHOOL-PRINTER-AUTO-SWITCH-PHASE-1-V1.1-VERIFICATION-REPORT.md) (`11,885` bytes, SHA-256: `36E5A871AE910D0D8FAC5DD17020E635F8A3A709A8D7ECB619C7828FE10C4A13`)

---

## Document Control, Version History & Evidence Legend

| Version | Date (Host Clock) | Author / Agent | Status | Summary of Changes |
|---|---|---|---|---|
| **1.0** | `2026-11-19` | Project Specification | Superseded | Initial Phase 1 Implementation Plan (`WP-01`–`WP-10`, `AC-01`–`AC-10`, 11 states, 5 release gates). |
| **1.1** | `2026-11-19` / `2026-11-20` | Google Antigravity | Preserved Historical Artifact | Closed initial review findings `H-01`–`H-03`, `M-01`–`M-05`, `L-01`–`L-02` (`AC-01`–`AC-14`). |
| **1.2** | `2026-11-20T19:40:00+07:00` | Google Antigravity | **Current Standalone Specification** | Consolidated standalone revision closing all findings from the Independent Adversarial Architecture Audit (`P1-AUD-04`): `NEW-H-01`–`NEW-H-03`, `NEW-M-01`–`NEW-M-08`, `NEW-L-01`–`NEW-L-02`, plus all prior findings `H-01`–`L-02`. Defines two-stage physical root counting vs. serial validation, complete `CfgMgr32.dll` top-down & phantom enumeration (`CONFIGRET` logging), cross-registration queue ownership collision prevention, fail-closed `WorkOffline` handling, non-atomic kernel/Spooler disconnect rules, print-job routing UX boundaries, immutable configuration generation snapshots, `AbandonedMutexException` & startup ready-handshake, two-call dynamic `GetDefaultPrinterW` buffer sizing, verified vs. unverified offline registrations, backup restore validation, active registration invalidation, drift detection, and `AC-01`–`AC-20`. |

### Evidence Classification Legend

Every technical statement in this document is governed by one of four truthfulness tags:

- **`[VERIFIED]`** — Proven directly by read-only inspection on the host computer during Phase 0.
- **`[DESIGN REQUIREMENT]`** — Mandatory engineering constraint for Phase 1 implementation.
- **`[ASSUMPTION — REQUIRES VALIDATION]`** — Technical expectation based on Windows architecture that must be validated during testing.
- **`[NOT YET TESTED]`** — Capability or behavior that has not yet been executed on live hardware or across all target OS versions.

---

## 1. Project Scope and Exclusions

### 1.1 Core Objective (`[DESIGN REQUIREMENT]`)

Build a Windows desktop and System Tray application in C# targeting `.NET 10 LTS` (`net10.0-windows` / WPF) that automatically detects when a physical Canon PIXMA G2010 USB printer is connected to a school computer, counts all connected physical Canon G2010 root devices before validating serial format, identifies the physical unit by its hardware USB Serial Number, resolves and verifies its live Windows Print Spooler queue and queue ownership, maps it to a verified room registration, and switches the Windows Default Printer (`SetDefaultPrinterW` followed by independent `GetDefaultPrinterW` read-back) when—and only when—all safety preconditions are satisfied.

### 1.2 In-Scope Capabilities (`[DESIGN REQUIREMENT]`)

1. Real-time detection of Canon PIXMA G2010 (`VID_04A9&PID_183A`) USB connection and disconnection events.
2. Two-stage physical device evaluation:
   - **Stage A (Physical Root Counting)**: Count all present root USB devnodes matching `^USB\\VID_04A9&PID_183A\\[^\\]+$` (excluding `&MI_` interface children) so synthesized/malformed root IDs never disappear from multi-device counting (`NEW-H-01`).
   - **Stage B (Hardware Serial Validation)**: Only when `PresentPhysicalRootCount == 1`, validate that the third segment is a true hardware serial (`^[A-Za-z0-9]{4,32}$`, containing no `&`).
3. Live 4-layer PnP hierarchy, `DEVPKEY_Device_ContainerId`, dynamic `USB00x` port, and Print Spooler single-port queue resolution using `CfgMgr32.dll` (`NEW-H-02`).
4. Cross-registration queue ownership collision detection (`QUEUE_COLLISION_WITH_REGISTERED_ROOM`) so one room's printer can never hijack a queue owned by another registered serial (`NEW-H-03`, `NEW-M-08`).
5. Interactive Room Registration UI distinguishing **Currently Connected Devices (Live)** from **Previously Connected Devices Found in Windows PnP (Offline)**, and distinguishing **`VERIFIED`** registrations from **`UNVERIFIED_OFFLINE`** pre-registrations (`M-01`, Section 6).
6. Fail-closed automatic Default Printer switching (`WP-05`) that refuses to call `SetDefaultPrinterW` if the resolved queue remains `WorkOffline == True` after bounded retries (`NEW-M-01`).
7. Strict multi-device blocking (`MULTIPLE_DEVICES_BLOCKED`) whenever $\ge 2$ physical Canon G2010 root nodes are present (`WP-06`).
8. Non-intrusive, read-only monitoring of `LegacyDefaultPrinterMode` (`H-03`, `NEW-M-05`) and external default printer drift (`NEW-M-05`, `NEW-M-08`).
9. Crash-safe atomic JSON configuration persistence, validated backup restoration (`NEW-M-06`), corrupt-file quarantine (`L-01`), and bounded log retention (`NEW-L-02`).
10. System Tray operation with explicit transient states (`Resolving Printer`, `Switching Printer`, `Active`) and single-instance activation with `AbandonedMutexException` recovery and ready-handshake synchronization (`L-02`, `NEW-M-03`, `NEW-M-05`).

### 1.3 Explicit Exclusions — Out of Scope for Phase 1 (`[DESIGN REQUIREMENT]`)

Unless separately authorized by the user in a later phase, Phase 1 MUST NOT implement:

- Cloud synchronization or external network communication.
- Multi-computer fleet management or remote administration.
- Network printer discovery (WSD, IPP, TCP/IP ports).
- Automatic printer driver installation or firmware updates.
- Printer maintenance operations (nozzle check, head cleaning, ink reset).
- Automatic fallback to another room or arbitrary default printer on error or disconnect.
- Automatic rerouting or moving of already-spooled print jobs between queues.
- Silent modifications to the Windows Registry, Print Spooler queues, or system policies.

---

## 2. Hardware Assumptions and Limitations

### 2.1 Verified Phase 0 Historical Hardware Baseline (`[VERIFIED]`)

During Phase 0 ([SCHOOL-PRINTER-AUTO-SWITCH-HARDWARE-AUDIT-REPORT.md](file:///D:/SchoolPrinterAutoSwitch/SCHOOL-PRINTER-AUTO-SWITCH-HARDWARE-AUDIT-REPORT.md)), read-only inspection on the host computer (`Microsoft Windows 11 Home Insider Preview`, Version `10.0.26320`, Build `26320`, 64-bit) established:

1. **Toolchain & Runtime State on Host (`[VERIFIED]`)**:
   - Installed Runtimes: `Microsoft.NETCore.App` and `Microsoft.WindowsDesktop.App` versions `8.0.29`, `9.0.18`, and `10.0.10`.
   - Installed SDKs (`dotnet --list-sdks`): **None** (`C:\Program Files\dotnet\sdk` does not exist).
   - Installed Printer Driver: `Canon G2010 series` (`oem10.inf` / `oem5.inf`, DriverVersion `844510829609000`).
2. **Six (6) Historical Physical Canon PIXMA G2010 Printers Recorded in Windows PnP (`[VERIFIED]`)**:
   Every recorded unit reported `VID_04A9&PID_183A` with a unique 6-character hexadecimal hardware serial number and a complete 4-layer PnP hierarchy unified by `DEVPKEY_Device_ContainerId`:

   | Unit # | Hardware USB Serial | Root Composite `InstanceId` | `MI_01` Printing Support Child | `USBPRINT` Child Node | Historical Port | Historical Windows Queue Name | Shared `ContainerId` |
   |---:|---|---|---|---|---|---|---|
   | **1** | **`9FDE37`** | `USB\VID_04A9&PID_183A\9FDE37` | `USB\VID_04A9&PID_183A&MI_01\6&13E0CE75&1&0001` | `USBPRINT\CANONG2010_SERIES\7&4AC25E9&0&USB001` | `USB001` | `Canon ห้องป.2` | `{975CD6B2-057F-55D3-8634-9C9E89021321}` |
   | **2** | **`25473A`** | `USB\VID_04A9&PID_183A\25473A` | `USB\VID_04A9&PID_183A&MI_01\6&1752833&4&0001` | `USBPRINT\CANONG2010_SERIES\7&1AF27DEA&0&USB003` | `USB003` | `Canon G2010 series (Copy 1)` | `{DABBD10B-C026-5E67-9379-BAF6E08F3858}` |
   | **3** | **`2526DD`** | `USB\VID_04A9&PID_183A\2526DD` | `USB\VID_04A9&PID_183A&MI_01\6&59951B4&3&0001` | `USBPRINT\CANONG2010_SERIES\7&7F0A9E5&0&USB005` | `USB005` | `Canon G2010 series (Copy 2)` | `{427BBF6C-4BFD-518A-8495-DF83A71BA796}` |
   | **4** | **`B5F219`** | `USB\VID_04A9&PID_183A\B5F219` | `USB\VID_04A9&PID_183A&MI_01\6&ADE820A&3&0001` | `USBPRINT\CANONG2010_SERIES\7&2637270B&0&USB007` | `USB007` | `Canon G2010 series (Copy 3)` | `{0E18F30E-18EE-5CE3-9E85-B424948C8547}` |
   | **5** | **`252D1C`** | `USB\VID_04A9&PID_183A\252D1C` | `USB\VID_04A9&PID_183A&MI_01\6&2A3CFF9B&3&0001` | `USBPRINT\CANONG2010_SERIES\7&1A1AE5DD&0&USB008` | `USB008` | `Canon G2010 series` | `{7CD4548C-5801-5E8D-AFCE-6CE00F874E56}` |
   | **6** | **`B0098A`** | `USB\VID_04A9&PID_183A\B0098A` | `USB\VID_04A9&PID_183A&MI_01\6&35B09A4D&2&0001` | `USBPRINT\CANONG2010_SERIES\7&2885CFA0&0&USB010` | `USB010` | `Canon G2010 series (Copy 4)` | `{C37750F7-88DC-590C-AA0B-4A77CF43BF66}` |

3. **Host Registry Default Printer Policy (`[VERIFIED]`)**:
   - On the inspected host PC, `HKCU\Software\Microsoft\Windows NT\CurrentVersion\Windows\LegacyDefaultPrinterMode` is `1` and `Device` is `"Canon G2010 series (Copy 4),winspool,Ne10:"`.

### 2.2 Hardware Assumptions and Evidence Limitations

1. **Historical PnP Snapshot vs. Live Runtime Behavior (`[NOT YET TESTED]`)**:
   - All 6 Canon PIXMA G2010 printers were disconnected (`Present = False`, `WorkOffline = True`) during Phase 0. Historical PnP data proves how Windows recorded those 6 devices previously, **but does not prove live runtime enumeration timing or live switching**. Live physical testing is deferred to `Test Group C` (`Gate 4`).
2. **Uniqueness of Additional Units #7–#10 (`[ASSUMPTION — REQUIRES VALIDATION]`)**:
   - Factory USB serial uniqueness is verified for units #1–#6 (`[VERIFIED]`), and assumed for units #7–#10 (`[ASSUMPTION — REQUIRES VALIDATION]`). If two physical units ever shared a cloned hardware serial, software could not distinguish them when connected one at a time; when connected simultaneously, Windows assigns a synthesized `&` instance ID to the second unit, which Version 1.2 catches via Stage A root counting (`NEW-H-01`).
3. **Generic Queue Names Do Not Prove Physical Classroom Identity (`[VERIFIED]`)**:
   - Five of the six historical queues have generic names (`Canon G2010 series` and `Copy 1..4`). A generic queue name provides **zero proof** of which physical classroom a serial belongs to (Section 6.1).
4. **Dynamic `USB00x` Port Allocation (`[DESIGN REQUIREMENT]`)**:
   - Virtual printer ports (`USB001`..`USB011`) are dynamically managed by `usbprint.sys` and can be reassigned after driver reinstalls or manual port edits. A stored `USB00x` port is historical metadata only and is never trusted without live PnP verification (`NEW-M-08`).
5. **Timestamp Provenance Note (`[VERIFIED]`)**:
   - The host system clock is set to November 2026 (`2026-11-19` / `2026-11-20`). Minor 3–4 minute offsets between internal report header timestamps and filesystem `LastWriteTime` in Phase 0 and v1.1 historical documents are preserved untouched as historical provenance records.

---

## 3. Architecture and Component Responsibilities

The application is partitioned into four decoupled layers (`[DESIGN REQUIREMENT]`):

```mermaid
flowchart TD
    subgraph L1["1. Presentation Layer (WPF + System Tray)"]
        MW["MainStatusWindow (Shows IDLE / Resolving Printer / Switching Printer / Active / Blocked)"]
        RW["RoomRegistrationWindow (Live Verified + Offline Pre-Registration with Verification Gate)"]
        DW["DiagnosticsWindow (PnP Tree, CONFIGRET/Win32 Logs, Policy & Drift Alerts)"]
        TRAY["SystemTrayService (NotifyIcon + Truthful Status & Notifications)"]
    end

    subgraph L2["2. Domain & Coordination Core (Hardware-Independent)"]
        COORD["DeviceChangeCoordinator (Single-Reader Channel + DetectionGeneration + ConfigGeneration)"]
        SM["PrinterSwitchStateMachine (11 Explicit States)"]
        COUNT["PhysicalRootCounter (Stage A: Counts All VID_04A9&PID_183A Roots Before Serial Format Check)"]
        RES["PhysicalDeviceIdentityResolver (Stage B: 4-Layer PnP + ContainerId + Port + Queue Ownership)"]
        REG["RoomRegistrationService (Immutable Snapshots + Ownership & Verification State Enforcement)"]
        SW["DefaultPrinterSwitchingService (8 Preconditions + Dynamic Buffer GetDefaultPrinterW + DryRun)"]
        DRIFT["ActiveStateDriftMonitor (WM_SETTINGCHANGE + Periodic 15s GetDefaultPrinterW Verification)"]
    end

    subgraph L3["3. Persistence & Observability Layer"]
        CFG["JsonConfigurationStore (Serialized Lock + .tmp Flush/ReadBack + Validated .bak Restore + Quarantine)"]
        LOG["StructuredDiagnosticLogger (CONFIGRET Hex/Dec + Win32 Codes + 30-Day / 50MB Safe Rotation)"]
    end

    subgraph L4["4. Windows Native Integration Layer (Behind Interfaces)"]
        PNP["CfgMgr32PnpEnumerator : IPnpDeviceEnumerator (CM_Get_Device_ID_ListW + CM_Locate_DevNodeW)"]
        SPOOL["WinSpoolGateway : IPrintSpoolerGateway (EnumPrintersW + Set/GetDefaultPrinterW + SendMessageTimeoutW)"]
        NOTIF["Win32DeviceNotificationSink : IDeviceNotificationSink (WM_DEVICECHANGE + WM_SETTINGCHANGE)"]
        POL["RegistryPolicyInspector : IWindowsPrinterPolicyInspector (Read-Only LegacyDefaultPrinterMode)"]
        IPC["SingleInstanceManager (AbandonedMutexException Recovery + Ready-Handshake EventWaitHandle)"]
    end

    NOTIF -->|"Device / Setting Signal"| COORD
    COORD --> COUNT
    COUNT -->|"Exactly 1 Physical Root"| RES
    RES --> PNP
    RES --> SPOOL
    RES --> REG
    COORD --> SM
    SM --> SW
    SW --> SPOOL
    SW --> POL
    DRIFT --> SPOOL
    DRIFT --> COORD
    REG --> CFG
    L1 --> COORD
    L1 --> REG
    L2 --> LOG
```

### Component Responsibilities (`[DESIGN REQUIREMENT]`)

| Component | Layer | Primary Responsibility |
|---|---|---|
| `SingleInstanceManager` | L4 | Acquires named per-user Mutex (handling `AbandonedMutexException`), initializes IPC listener *before* completing startup ready-handshake, and forwards second-instance activation requests to the UI thread (`NEW-M-05`). |
| `Win32DeviceNotificationSink` | L4 | Hooks WPF `HwndSource` `WndProc` to receive `WM_DEVICECHANGE` and `WM_SETTINGCHANGE` and enqueues non-blocking signals to `DeviceChangeCoordinator` without running PnP/Spooler calls on the UI thread. |
| `CfgMgr32PnpEnumerator` (`IPnpDeviceEnumerator`) | L4 | Executes top-down device ID list enumeration (`CM_Get_Device_ID_List_SizeW`, `CM_Get_Device_ID_ListW`), locates devnodes (`CM_Locate_DevNodeW` with `NORMAL` or `PHANTOM` flags), walks parent/child/sibling handles, reads `DEVPKEY_*` properties (`CM_Get_DevNode_PropertyW`), and returns strongly-typed `CONFIGRET` results (`NEW-H-02`). |
| `WinSpoolGateway` (`IPrintSpoolerGateway`) | L4 | Enumerates local printer queues (`EnumPrintersW` level 2), performs dynamic two-call buffer sizing for `GetDefaultPrinterW`, invokes `SetDefaultPrinterW`, classifies Win32 Spooler errors per operation, and broadcasts `WM_SETTINGCHANGE` via `SendMessageTimeoutW` (`500 ms`) (`M-03`, Section 6). |
| `RegistryPolicyInspector` (`IWindowsPrinterPolicyInspector`) | L4 | Reads `HKCU\Software\Microsoft\Windows NT\CurrentVersion\Windows\LegacyDefaultPrinterMode` read-only and classifies it into `DISABLED (1)`, `ENABLED (0)`, or `MISSING_REQUIRES_VALIDATION (null)` (`H-03`, `NEW-M-05`). |
| `DeviceChangeCoordinator` | L2 | Serializes all hardware signals, configuration mutation triggers, pause/resume commands, and drift checks using monotonically increasing `DetectionGeneration` and `ConfigGeneration` counters (`H-02`, `NEW-M-04`). |
| `PhysicalRootCounter` | L2 | **Stage A**: Counts all present physical Canon G2010 root composite devnodes before serial validation so malformed/synthesized root IDs still trigger `MULTIPLE_DEVICES_BLOCKED` when $>1$ device is connected (`NEW-H-01`). |
| `PhysicalDeviceIdentityResolver` | L2 | **Stage B**: Validates the hardware serial, traverses the 4-layer PnP tree, corroborates `ContainerId` and `USB00x` port, verifies single-port queue readiness (`WorkOffline == False`), and enforces cross-registration queue ownership (`NEW-H-03`, `NEW-M-01`). |
| `RoomRegistrationService` | L2 | Serializes registration mutations, publishes immutable `ConfigurationSnapshot` instances stamped with `ConfigGeneration`, enforces `VERIFIED` vs. `UNVERIFIED_OFFLINE` rules, and invalidates active state when the currently `ACTIVE` registration is edited or deleted (`NEW-M-04`, `NEW-M-07`). |
| `DefaultPrinterSwitchingService` | L2 | Enforces all 9 switching preconditions, performs final pre-switch presence/generation checks, executes or dry-runs `SetDefaultPrinterW`, verifies via `GetDefaultPrinterW`, and fails closed on any discrepancy (`WP-05`, `NEW-M-02`). |
| `ActiveStateDriftMonitor` | L2 | Monitors `WM_SETTINGCHANGE` and runs a lightweight periodic (`15 s`) `GetDefaultPrinterW` check while `ACTIVE` to detect if another process or Windows overrides the default printer (`NEW-M-05`, `NEW-M-08`). |
| `JsonConfigurationStore` (`IRoomRegistryStore`) | L3 | Performs thread-safe atomic writes (`.tmp` flush + read-back $\rightarrow$ `.bak` $\rightarrow$ replace), validates backup files before restoration (`NEW-M-06`), and quarantines corrupt files to `printers.corrupted.<yyyyMMdd-HHmmss>.json` (`L-01`). |
| `StructuredDiagnosticLogger` | L3 | Writes structured logs with `CONFIGRET` (hex + decimal) and Win32 error codes, and enforces bounded log retention (30 days / 50 MB) without touching the active open log file (`NEW-H-02`, `NEW-L-02`). |

---

## 4. PnP Enumeration and Identity Resolution

### 4.1 Two-Stage Physical Root Counting vs. Serial Validation (`[DESIGN REQUIREMENT]`, `Finding NEW-H-01`)

To prevent a physical Canon PIXMA G2010 with a missing, corrupted, or colliding USB serial descriptor (to which Windows assigns a hub-synthesized instance ID containing `&` in the third segment, e.g., `USB\VID_04A9&PID_183A\6&13E0CE75&0&3`) from being invisible to the multi-device counter, device identification MUST execute in two strictly ordered stages:

#### Stage A — Physical Root Device Counting (Executed First)
1. Enumerate all **present** USB device instance IDs via `CfgMgr32.dll` (`CM_GETIDLIST_FILTER_ENUMERATOR | CM_GETIDLIST_FILTER_PRESENT`, enumerator `"USB"`).
2. Filter for physical Canon PIXMA G2010 **root composite devnodes** using the Stage A Root Pattern:
   ```text
   ^USB\\VID_04A9&PID_183A\\[^\\]+$
   ```
   *(Case-insensitive. Because the second segment is strictly `VID_04A9&PID_183A` with no `&MI_00` or `&MI_01` suffix, this matches every physical Canon G2010 root composite device—including any root device with a synthesized `&` third segment—while excluding all `MI_00` Scanner and `MI_01` Printing Support child interface nodes).*
3. For each candidate root ID, call `CM_Locate_DevNodeW(..., CM_LOCATE_DEVNODE_NORMAL)` and `CM_Get_DevNode_Status` to confirm the device is currently present and started (`(status & DN_STARTED) != 0`). Never count phantom/offline devices as connected.
4. Let `PresentPhysicalRootCount` be the number of distinct present root devnodes:
   - If `PresentPhysicalRootCount == 0` $\Rightarrow$ Transition to **`IDLE`** (`0` `SetDefaultPrinterW` calls).
   - If `PresentPhysicalRootCount > 1` $\Rightarrow$ Transition immediately to **`MULTIPLE_DEVICES_BLOCKED`** (`0` `SetDefaultPrinterW` calls). **Do not inspect serial validity to discard a second physical root device.**
   - If and only if `PresentPhysicalRootCount == 1` $\Rightarrow$ Proceed to **Stage B**.

#### Stage B — Hardware Serial Eligibility Validation (Executed Only When `PresentPhysicalRootCount == 1`)
1. Extract the third segment (`<RAW_SERIAL>`) after the second backslash of `USB\VID_04A9&PID_183A\<RAW_SERIAL>`.
2. Validate `<RAW_SERIAL>` against the Hardware Serial Rule:
   - Must **not** contain `&` (rejects Windows hub-synthesized instance IDs).
   - Must match `^[A-Za-z0-9]{4,32}$` (alphanumeric, 4 to 32 characters).
3. If `<RAW_SERIAL>` fails validation:
   - Transition immediately to **`IDENTITY_UNRESOLVED`** with reason `INVALID_OR_SYNTHESIZED_USB_SERIAL`.
   - Log the raw `InstanceId` and make **`0`** `SetDefaultPrinterW` calls.
4. If valid, normalize `<SERIAL> = <RAW_SERIAL>.ToUpperInvariant()`.

### 4.2 Complete `CfgMgr32.dll` Enumeration & `CONFIGRET` Error Handling (`[DESIGN REQUIREMENT]`, `Finding NEW-H-02`)

`CM_Locate_DevNodeW` requires a caller-supplied device instance ID string and **cannot** enumerate unknown device serials on its own. `IPnpDeviceEnumerator` MUST implement the complete `CfgMgr32.dll` workflow below:

#### Required Native APIs (`CfgMgr32.dll`)
1. `CM_Get_Device_ID_List_SizeW(out uint pulLen, string? pszFilter, uint ulFlags)`
2. `CM_Get_Device_ID_ListW(string? pszFilter, char[] Buffer, uint BufferLen, uint ulFlags)`
3. `CM_Locate_DevNodeW(out uint pdnDevInst, string pDeviceID, uint ulFlags)`
4. `CM_Get_DevNode_Status(out uint pulStatus, out uint pulProblemNumber, uint dnDevInst, uint ulFlags)`
5. `CM_Get_Parent(out uint pdnDevInst, uint dnDevInst, uint ulFlags)`
6. `CM_Get_Child(out uint pdnDevInst, uint dnDevInst, uint ulFlags)`
7. `CM_Get_Sibling(out uint pdnDevInst, uint dnDevInst, uint ulFlags)`
8. `CM_Get_Device_IDW(uint dnDevInst, char[] Buffer, uint BufferLen, uint ulFlags)`
9. `CM_Get_DevNode_PropertyW(uint dnDevInst, ref DEVPROPKEY PropertyKey, out uint PropertyType, byte[]? PropertyBuffer, ref uint PropertyBufferSize, uint ulFlags)`

#### Present vs. Historical (Phantom) Enumeration Modes
- **Live Connected Device Discovery**:
  - Call `CM_Get_Device_ID_List_SizeW` and `CM_Get_Device_ID_ListW` with `pszFilter = "USB"` and `ulFlags = CM_GETIDLIST_FILTER_ENUMERATOR | CM_GETIDLIST_FILTER_PRESENT` (`0x00000004 | 0x00000100`).
  - Parse the double-null-terminated (`MULTI_SZ`) buffer into individual device instance ID strings.
  - Locate each present devnode using `CM_Locate_DevNodeW(out devInst, instanceId, CM_LOCATE_DEVNODE_NORMAL)` (`0x00000000`).
- **Historical / Offline Device Discovery (for Registration UI `WP-04` Only)**:
  - Call `CM_Get_Device_ID_List_SizeW` and `CM_Get_Device_ID_ListW` with `pszFilter = "USB"` and `ulFlags = CM_GETIDLIST_FILTER_ENUMERATOR` (`0x00000004`, without `CM_GETIDLIST_FILTER_PRESENT`).
  - Any device ID matching `^USB\\VID_04A9&PID_183A\\([^&\\]+)$` that is **not** in the present set (or where `CM_Locate_DevNodeW(..., CM_LOCATE_DEVNODE_NORMAL)` returns `CR_NO_SUCH_DEVNODE`) is located using `CM_Locate_DevNodeW(out phantomDevInst, instanceId, CM_LOCATE_DEVNODE_PHANTOM)` (`0x00000001`) so its historical `ContainerId` and properties can be read and badged as **`OFFLINE`**.

#### `CONFIGRET` Error Handling & Tree Mutation Safety
- **Mandatory Technical Rule**: `CfgMgr32.dll` functions return a 32-bit `CONFIGRET` code directly (`CR_SUCCESS = 0x00000000`) and **do not set the thread's Win32 last error**. The implementation MUST NEVER call `Marshal.GetLastWin32Error()` to diagnose a `CfgMgr32.dll` failure.
- Every non-zero `CONFIGRET` return value must be logged with its symbolic name, hexadecimal value, and decimal value (e.g., `CR_NO_SUCH_DEVNODE [0x0000000D / 13]`, `CR_BUFFER_SMALL [0x0000001A / 26]`).
- **Buffer Resize Loop**: If `CM_Get_Device_ID_ListW` returns `CR_BUFFER_SMALL` (`0x1A`) because a USB device was plugged in between `CM_Get_Device_ID_List_SizeW` and `CM_Get_Device_ID_ListW`, retry sizing + retrieval up to 3 times.
- **Mid-Traversal Removal Handling**: If `CM_Get_Child`, `CM_Get_Sibling`, `CM_Get_DevNode_Status`, or `CM_Get_DevNode_PropertyW` returns `CR_NO_SUCH_DEVNODE` (`0x0D`) during the 4-layer walk, the device tree changed while being read; immediately abort the current walk attempt and let the coordinator's bounded retry loop (or removal cancellation token) re-evaluate from a fresh snapshot.

### 4.3 Nine-Step Live Hierarchy & Queue Resolution Pipeline (`[DESIGN REQUIREMENT]`)

Once Stage A confirms `PresentPhysicalRootCount == 1` and Stage B validates `<SERIAL>`:

1. **Locate Present Root Devnode**: `CM_Locate_DevNodeW(out rootNode, "USB\\VID_04A9&PID_183A\\" + serial, CM_LOCATE_DEVNODE_NORMAL)` and verify `CM_Get_DevNode_Status` has `DN_STARTED` (`0x00000008`) set and `DN_HAS_PROBLEM` (`0x00000400`) clear.
2. **Read Root `ContainerId`**: Query `DEVPKEY_Device_ContainerId` (`{8C7ED206-3F8A-4827-B3AB-AE9E1FAEFC6C}, 2`) on `rootNode`. Reject (`IDENTITY_UNRESOLVED`) if absent or `Guid.Empty`.
3. **Traverse to `MI_01` Printing Support Child**:
   - Walk direct children of `rootNode` (`CM_Get_Child` followed by `CM_Get_Sibling`), read each child's instance ID via `CM_Get_Device_IDW`, and verify `CM_Get_Parent(child) == rootNode`.
   - Select the unique child matching `^USB\\VID_04A9&PID_183A&MI_01\\` whose status is `DN_STARTED` and whose `DEVPKEY_Device_ContainerId` equals the root `ContainerId`. (If 0 or $>1$ match, return `PnPIncomplete` for retry, or `IDENTITY_UNRESOLVED` after retry exhaustion).
4. **Traverse to `USBPRINT` Child Node**:
   - Walk direct children of the `MI_01` devnode (`CM_Get_Child` / `CM_Get_Sibling`), verify `CM_Get_Parent(usbPrintNode) == mi01Node`, and select the unique active child matching `^USBPRINT\\CANONG2010_SERIES\\` with `DN_STARTED` and matching `ContainerId`.
5. **Resolve & Cross-Check Active `USB00x` Virtual Port**:
   - Extract the trailing port token from the `USBPRINT` instance ID (`&USB(\d{3,})`).
   - Corroborate against the read-only Registry key `HKLM\SYSTEM\CurrentControlSet\Control\DeviceClasses\{28d78fad-5a12-11d1-ae5b-0000f803a8c2}` where subkey `DeviceInstance` equals the `MI_01` instance ID (`#\Device Parameters` $\rightarrow$ `Base Name` + `Port Number` formatted as `USB00x`).
   - If the `USBPRINT` suffix and Registry `Port Number` disagree, fail closed with `IDENTITY_UNRESOLVED` (`PORT_MAPPING_MISMATCH`).
6. **Traverse to `SWD\PRINTENUM` PrintQueue Child**:
   - Walk direct children of `usbPrintNode` to locate the active `SWD\PRINTENUM\{GUID}` devnode (`DN_STARTED`), verify its `ContainerId` matches the root `ContainerId`, and read its `DEVPKEY_Device_FriendlyName` (`pnpQueueFriendlyName`).
7. **Match & Validate Windows Print Spooler Queue (`Finding M-05`)**:
   - Enumerate local print queues via `IPrintSpoolerGateway` (`EnumPrintersW` with `PRINTER_ENUM_LOCAL`, level 2 `PRINTER_INFO_2`).
   - **Reject Pooled / Multi-Port Queues**: Any queue whose `pPortName` contains a comma (`,`) or multiple port tokens is rejected immediately.
   - Select all queues whose trimmed `pPortName` is an **exact single-port case-insensitive match** to the verified `USB00x` port.
   - If `matchingQueues.Count == 0` or `matchingQueues.Count > 1`, fail closed with `IDENTITY_UNRESOLVED` (`AMBIGUOUS_OR_MISSING_SPOOLER_QUEUE`).
   - Verify that the single matching queue's `pPrinterName` matches `pnpQueueFriendlyName` (case-insensitive) from Step 6. If they disagree, fail closed with `IDENTITY_UNRESOLVED` (`PNP_SPOOLER_QUEUE_NAME_MISMATCH`).
8. **Enforce Cross-Registration Queue Ownership (`Finding NEW-H-03`)**:
   - Check the current immutable `ConfigurationSnapshot` (Section 5).
   - If any *other* registered printer entry (`entry.UsbSerial != serial`) owns `ResolvedQueueName` (`string.Equals(entry.OwnedQueueName, ResolvedQueueName, OrdinalIgnoreCase)`), fail closed immediately with **`IDENTITY_UNRESOLVED`** and reason **`QUEUE_COLLISION_WITH_REGISTERED_ROOM`**.
9. **Enforce Fail-Closed `WorkOffline` Verification (`Finding NEW-M-01`)**:
   - Inspect `PRINTER_INFO_2.Attributes` for `PRINTER_ATTRIBUTE_WORK_OFFLINE` (`0x00000400`) and `PRINTER_STATUS_PENDING_DELETION`.
   - If `WorkOffline == True` during attempts `1..5` of the `RESOLVING` retry loop, treat as transient enumeration lag and retry after `500 ms`.
   - **Fail-Closed Rule**: If `WorkOffline == True` persists after attempt `6` (the final retry), **DO NOT call `SetDefaultPrinterW`**. Transition to **`SWITCH_FAILED`** with error code **`QUEUE_WORK_OFFLINE`**, preserve the previous Windows Default Printer (`SetDefaultPrinterW` call count = `0`), and notify the user that the queue is set to "Work Offline" in Windows.

---

## 5. Queue Ownership, Mapping, and Drift Management

### 5.1 Separation of Identity and Queue Concepts (`[DESIGN REQUIREMENT]`, `Findings NEW-H-03, NEW-M-08`)

The architecture strictly distinguishes five separate concepts that must never be conflated:

| Concept | Definition | Persistence / Lifetime | Trust Rule |
|---|---|---|---|
| **1. Registered Physical Device Identity** | `UsbSerial` + `RoomName` + `VerificationStatus` (`VERIFIED` vs. `UNVERIFIED_OFFLINE`) stored in `printers.json`. | Persistent in `printers.json` | Authorizes room mapping only when `VerificationStatus == VERIFIED`. |
| **2. Explicit Registered Queue Ownership (`OwnedQueueName`)** | The current Windows Printer Queue name explicitly assigned/bound to a registered `UsbSerial` in `printers.json`. | Persistent in `printers.json`; unique across all registrations | Enforces 1-to-1 ownership so no other serial can hijack a registered room's queue (`NEW-H-03`). |
| **3. Historical Audit Metadata (`LastVerifiedQueueName`, `LastVerifiedPort`)** | Diagnostic record of the last queue name and `USB00x` port seen during a verified connection. | Informational metadata in `printers.json` | Never used as proof of current port or identity. |
| **4. Current Live PnP & Spooler Mapping** | The runtime tuple `(LiveUsbSerial, LiveContainerId, LiveUsbPort, LiveSpoolerQueueName, LiveWorkOffline)` resolved from `CfgMgr32` + `winspool.drv`. | Ephemeral (valid only for the current `DetectionGeneration`) | Must be freshly resolved and consistent on every switch evaluation. |
| **5. Current Windows Default Printer** | The per-user string returned by `GetDefaultPrinterW` at the moment of inspection. | Ephemeral OS per-user state (`HKCU`) | Must be verified before and after switching, and monitored for external drift while `ACTIVE`. |

### 5.2 Queue Rename, Recreation, Port Reassignment & Cross-Room Collision Rules (`[DESIGN REQUIREMENT]`, `Findings NEW-H-03, NEW-M-08`)

1. **Dynamic USB Port Reassignment (Same Queue, New `USB00x` Port)**:
   - If registered serial `9FDE37` (`OwnedQueueName = "Canon ห้องป.2"`) moves from `USB001` to `USB009`, and Windows binds `"Canon ห้องป.2"` to `USB009` with matching `ContainerId` and `SWD\PRINTENUM` node:
   - Live resolution finds `"Canon ห้องป.2"` on `USB009`. Since `"Canon ห้องป.2"` matches `9FDE37`'s own `OwnedQueueName` (and does not collide with any other serial's `OwnedQueueName`), switching succeeds and `LastVerifiedPort` is updated to `"USB009"`.
2. **Cross-Registration Queue Ownership Collision (`QUEUE_COLLISION_WITH_REGISTERED_ROOM`)**:
   - Suppose `Serial A` (`9FDE37`, Room P.2) owns queue `"Canon ห้องป.2"`, and `Serial B` (`25473A`, Room P.3) owns queue `"Canon G2010 series (Copy 1)"`.
   - If `Serial B` is connected and its live `USB00x` port resolves to `"Canon ห้องป.2"` (which is owned by `Serial A`), the resolver detects `ResolvedQueueName == Serial_A.OwnedQueueName`.
   - **Mandatory Fail-Closed Behavior**:
     - Abort switching (`0` `SetDefaultPrinterW` calls).
     - Transition to **`IDENTITY_UNRESOLVED`** with diagnostic code **`QUEUE_COLLISION_WITH_REGISTERED_ROOM`**.
     - Display a clear warning showing both conflicting rooms (`Serial B / Room P.3` resolved to queue `"Canon ห้องป.2"` owned by `Serial A / Room P.2`) and require explicit user confirmation in the Registration UI before rebinding queue ownership.
3. **Queue Renamed or Deleted/Recreated in Windows**:
   - If `Serial A` (`9FDE37`) is connected and its live 4-layer PnP hierarchy (`Root` $\rightarrow$ `MI_01` $\rightarrow$ `USBPRINT` $\rightarrow$ `SWD\PRINTENUM` + Spooler port match) resolves to a renamed or recreated queue `"Printer_P2_New"` that differs from `Serial A.OwnedQueueName` (`"Canon ห้องป.2"`):
   - **Fail-Closed Rebinding Rule**: Even if `"Printer_P2_New"` is not owned by any other serial, the application must **not** silently overwrite `OwnedQueueName` or auto-switch without user confirmation if `OwnedQueueName` differs from `LiveSpoolerQueueName`. Instead, it transitions to **`IDENTITY_UNRESOLVED`** with reason **`REGISTERED_QUEUE_NAME_DRIFT`**, prompts the user (`"Printer for ห้อง ป.2 (Serial 9FDE37) is now using Windows queue 'Printer_P2_New' instead of 'Canon ห้องป.2'. Update registration?"`), and switches only after the user confirms the queue rebinding (which increments `ConfigGeneration` and triggers a fresh `RESOLVING` scan).

---

## 6. Registration Workflow (`WP-04`)

### 6.1 Verified Live Registration vs. Unverified Offline Pre-Registration (`[DESIGN REQUIREMENT]`, `Findings M-01, Section 6`)

Because 5 of the 6 historical queues in Phase 0 have generic names (`Canon G2010 series` and `Copy 1..4`), an unplugged historical PnP record cannot prove by itself which physical classroom that serial belongs to. Therefore, every registration record in `printers.json` carries an explicit `VerificationStatus`:

| Registration Status | How Created | Can Authorize Automatic Switching (`SetDefaultPrinterW`)? | Required Action to Become `VERIFIED` |
|---|---|---|---|
| **`VERIFIED`** |1) Printer is physically connected (`Present == True`), passes the 9-step live PnP/queue check, and the user confirms its Room Name; **OR**<br/>2) User pre-registers an offline PnP serial by explicitly entering/confirming the physical serial number read from the printer hardware label and completes a one-time live connection confirmation when plugged in. | **YES** (when physically connected and all 9 preconditions pass) | Already verified. |
| **`UNVERIFIED_OFFLINE`** | User pre-assigns a provisional room name to an `OFFLINE (Historical Windows PnP Record)` serial without live physical connection verification. | **NO (`0` `SetDefaultPrinterW` calls)** | When that physical serial is later connected via USB, the application detects the `UNVERIFIED_OFFLINE` record, displays a one-click confirmation prompt (`"Physical printer Serial <SERIAL> (Queue: <QUEUE>) is connected. Confirm this printer belongs to room '<ROOM>'?"`), and upgrades `VerificationStatus` to `VERIFIED` upon user confirmation (triggering a fresh `RESOLVING` scan). |

### 6.2 Registration Uniqueness & Mutation Rules (`[DESIGN REQUIREMENT]`)

1. **Strict 1-to-1-to-1 Uniqueness**:
   - `UsbSerial` (normalized uppercase alphanumeric) must be unique across all registrations.
   - `RoomName` (trimmed, case-insensitive) must be unique across all registrations.
   - `OwnedQueueName` (trimmed, case-insensitive) must be unique across all registrations (`NEW-H-03`).
2. **No Silent Overwrites**: Editing an existing room's serial/queue or deleting a registration requires an explicit confirmation modal displaying the before and after values.
3. **Active Registration Mutation Invalidation (`Findings NEW-M-04, NEW-M-07`)**:
   - Every save, edit, delete, or backup restore operation in `RoomRegistrationService` increments `ConfigGeneration`, cancels any in-flight `DetectionGeneration` token, invalidates the current `ACTIVE` state immediately (if the application was `ACTIVE`), and enqueues a fresh coordinator scan against the new immutable `ConfigurationSnapshot`.

---

## 7. State Machine and Transition Rules

### 7.1 The 11 Explicit Application States (`[DESIGN REQUIREMENT]`)

| State | UI Status Label (`NEW-M-03`) | Meaning | Allowed `SetDefaultPrinterW` Calls |
|---|---|---|---:|
| **`IDLE`** | `Idle — No Printer Connected` | Zero physical Canon PIXMA G2010 root devices connected | `0` |
| **`DEVICE_DETECTED`** | `Resolving Printer (Waiting for USB...)` | USB change notification received; `800 ms` debounce timer active | `0` |
| **`RESOLVING`** | `Resolving Printer (Verifying Identity & Queue...)` | Stage A root count, Stage B serial validation, and 4-layer PnP/Spooler checks in progress (up to 6 polls $\times$ `500 ms`) | `0` |
| **`READY`** | `Resolving Printer (Verified — Preparing Switch)` | Exactly 1 `VERIFIED` registered physical printer and its online single-port queue are verified | `0` |
| **`SWITCHING`** | `Switching Printer (Updating Default Printer...)` | Final presence/generation check passed; `SetDefaultPrinterW` and `GetDefaultPrinterW` read-back in progress | `1` (or `0` if already default / Dry Run) |
| **`ACTIVE`** | `Active — Room: <RoomName> (<QueueName>)` | `GetDefaultPrinterW` read-back independently confirmed the verified queue is the Windows Default Printer | `0` |
| **`UNKNOWN_DEVICE`** | `Action Needed — Unregistered Printer (or Unverified Pre-Registration)` | Connected physical printer has valid serial + queue, but is either unregistered or `UNVERIFIED_OFFLINE` awaiting user confirmation | `0` |
| **`IDENTITY_UNRESOLVED`** | `Blocked — Printer Identity or Queue Mapping Unresolved` | Synthesized/invalid serial, incomplete PnP tree, `ContainerId` mismatch, pooled port, queue collision (`QUEUE_COLLISION_WITH_REGISTERED_ROOM`), or queue drift (`REGISTERED_QUEUE_NAME_DRIFT`) | `0` |
| **`MULTIPLE_DEVICES_BLOCKED`** | `Blocked — Multiple Canon G2010 Printers Connected` | Stage A root count detected $\ge 2$ present physical Canon G2010 root devnodes (regardless of serial validity) | `0` |
| **`SWITCH_FAILED`** | `Error — Failed to Switch Default Printer` | Print Spooler error, queue remained `WorkOffline == True` (`QUEUE_WORK_OFFLINE`), `SetDefaultPrinterW` failed, `GetDefaultPrinterW` read-back mismatch, or external default drift failed re-verification | `0` |
| **`PAUSED`** | `Paused — Automatic Switching Disabled` | Automatic switching paused by user via UI or System Tray | `0` |

### 7.2 Complete State Transition Matrix (`[DESIGN REQUIREMENT]`, `Findings M-04, NEW-M-01..08`)

| From State | Event / Trigger | To State | Required Coordinator & Spooler Action |
|---|---|---|---|
| `IDLE` | `WM_DEVICECHANGE` arrival or startup scan | `DEVICE_DETECTED` $\rightarrow$ `RESOLVING` | Increment `DetectionGeneration`, start `800 ms` debounce (`2,500 ms` max cap), then enter `RESOLVING`. |
| `DEVICE_DETECTED` / `RESOLVING` | Stage A count finds `0` present root devices (unplugged during debounce/scan) | `IDLE` | Cancel current generation token, make `0` switch calls, retain current Windows Default Printer. |
| `DEVICE_DETECTED` / `RESOLVING` | Stage A count finds $\ge 2$ present root devices (`^USB\\VID_04A9&PID_183A\\[^\\]+$`) | `MULTIPLE_DEVICES_BLOCKED` | Make `0` switch calls; notify user to leave only 1 Canon G2010 connected (`NEW-H-01`). |
| `RESOLVING` | Stage A count == `1`, but Stage B serial invalid (`&` or non-alphanumeric), PnP hierarchy incomplete after 6 polls, `ContainerId`/port mismatch, pooled port, `QUEUE_COLLISION_WITH_REGISTERED_ROOM`, or `REGISTERED_QUEUE_NAME_DRIFT` | `IDENTITY_UNRESOLVED` | Make `0` switch calls; record `CONFIGRET` / conflict code and display specific diagnostic reason (`NEW-H-02`, `NEW-H-03`, `NEW-M-08`). |
| `RESOLVING` | Stage A == `1`, 4-layer mapping verified, queue online, but serial is unregistered OR has `VerificationStatus == UNVERIFIED_OFFLINE` | `UNKNOWN_DEVICE` | Make `0` switch calls; prompt user to register room or confirm the `UNVERIFIED_OFFLINE` room binding. |
| `RESOLVING` | Stage A == `1`, 4-layer mapping verified, serial is `VERIFIED`, but queue remains `WorkOffline == True` after all 6 retry attempts (`3,000 ms`) | `SWITCH_FAILED` (`QUEUE_WORK_OFFLINE`) | **Fail closed (`NEW-M-01`)**: Make `0` `SetDefaultPrinterW` calls, keep previous Default Printer, warn user that queue is offline. |
| `RESOLVING` | Stage A == `1`, 4-layer mapping verified, serial is `VERIFIED`, queue is online (`WorkOffline == False`), Spooler healthy | `READY` $\rightarrow$ `SWITCHING` | Capture immutable `ConfigurationSnapshot` (`ConfigGen`), verify final presence + generation, proceed to switch. |
| `SWITCHING` | Pre-switch check sees `DetectionGeneration` or `ConfigGeneration` changed, or root devnode no longer `DN_STARTED` | `RESOLVING` (or `IDLE` if 0 devices) | Abort switch (`0` `SetDefaultPrinterW` calls) and let new generation evaluate. |
| `SWITCHING` | Target queue already Default (`GetDefaultPrinterW` match), OR `SetDefaultPrinterW` + `GetDefaultPrinterW` read-back match | `ACTIVE` | Broadcast `SendMessageTimeoutW` (`500 ms`), log before/after default printer, update UI to `Active` (`NEW-M-03`). |
| `SWITCHING` | Spooler error, `SetDefaultPrinterW` returns `false`, or `GetDefaultPrinterW` read-back mismatch | `SWITCH_FAILED` | Log Win32 error code and before/after queue names; alert user; never report success. |
| **`UNKNOWN_DEVICE`** / **`IDENTITY_UNRESOLVED`** | **User registers room, confirms `UNVERIFIED_OFFLINE` binding, or confirms queue rename rebinding in UI** | **`RESOLVING`** | **Increment `ConfigGeneration` and `DetectionGeneration`; run a full fresh live PnP + Spooler verification cycle before `READY` $\rightarrow$ `SWITCHING` (`NEW-M-04`).** |
| **`ACTIVE`** | **User edits or deletes the currently `ACTIVE` registration (or restores backup) (`NEW-M-07`)** | **`RESOLVING`** | **Immediately exit `ACTIVE`, invalidate active association, increment `ConfigGeneration` & `DetectionGeneration`, and run a fresh scan.** |
| **`ACTIVE`** | **`ActiveStateDriftMonitor` (via `WM_SETTINGCHANGE` or 15s poll) detects Default Printer changed externally (`NEW-M-05`, `NEW-M-08`)** | **`SWITCH_FAILED` (`EXTERNAL_DEFAULT_DRIFT`)** *(or `RESOLVING` if user clicks Re-Verify)* | **Immediately exit `ACTIVE` so UI never displays a false active default printer; notify user that Windows or another app changed the default printer to `<NewDefault>`.** |
| `ACTIVE` | Periodic health check or PnP removal detects connected printer unplugged or queue deleted | `IDLE` (if unplugged) / `SWITCH_FAILED` (if queue deleted while plugged in) | Retain last valid Windows Default Printer on USB disconnect; alert user if queue was deleted. |
| `MULTIPLE_DEVICES_BLOCKED` | USB removal event fires | `DEVICE_DETECTED` $\rightarrow$ `RESOLVING` | Increment generation, run fresh Stage A + Stage B scan; proceed only if exactly 1 valid device remains. |
| `Any State` | User clicks **Pause Automatic Switching** | `PAUSED` | Increment generation to cancel any in-flight scan/retry; make `0` switch calls while paused. |
| **`PAUSED`** | **User clicks Resume Automatic Switching** | **`RESOLVING`** | **Increment `DetectionGeneration` and execute a fresh live PnP scan (`M-04`).** |

---

## 8. Concurrency, Cancellation, and Configuration Synchronization

### 8.1 Dual-Generation Cancellation Model (`[DESIGN REQUIREMENT]`, `Findings H-02, NEW-M-04`)

The coordinator maintains two atomic 64-bit generation counters:
1. `long _detectionGeneration` — Incremented via `Interlocked.Increment` on every `WM_DEVICECHANGE` arrival/removal, Pause/Resume action, or manual re-scan request.
2. `long _configGeneration` — Incremented inside `RoomRegistrationService` whenever a registration is added, edited, deleted, verified, or restored from backup.

Every resolution task captures `(expectedDetectionGen, expectedConfigGen, immutableConfigSnapshot, cancellationToken)` at startup:
- **Initial Debounce**: `800 ms` (reset on new `WM_DEVICECHANGE` notifications, up to a strict **`2,500 ms` maximum debounce window** measured from the first event of the burst).
- **Bounded Readiness Retry Loop**: Up to **`6` attempts at `500 ms` intervals** (`3,000 ms` maximum retry window).
- **Lock-Free External Calls (`NEW-M-04`)**: `RoomRegistrationService` uses a short critical section (`lock (_syncRoot)`) *only* to swap an `ImmutableDictionary<string, PrinterRegistration>` snapshot and persist `printers.json`. **No lock is ever held while calling `CfgMgr32.dll`, `winspool.drv`, or waiting on retry timers.**
- **Stale Generation Abort**: Before every retry poll, before transitioning to `READY`/`SWITCHING`, and immediately before calling `SetDefaultPrinterW`, the worker checks:
  ```csharp
  if (token.IsCancellationRequested ||
       expectedDetectionGen != Volatile.Read(ref _detectionGeneration) ||
       expectedConfigGen != Volatile.Read(ref _configGeneration))
  {
      return ResolutionOutcome.CanceledByNewerGeneration;
  }
  ```

### 8.2 Non-Atomic Pre-Switch Presence Check & Post-Switch Disconnect Boundary (`[DESIGN REQUIREMENT]`, `Finding NEW-M-02`)

1. **Minimizing (Not Eliminating) the Pre-Switch Race Window**:
   - Immediately prior to invoking `SetDefaultPrinterW`, `DefaultPrinterSwitchingService` performs a final `CM_Get_DevNode_Status` check on the root devnode and verifies both `DetectionGeneration` and `ConfigGeneration`.
   - **Explicit Architectural Truthfulness (`NEW-M-02`)**: The Windows PnP Configuration Manager (`CfgMgr32.dll`) and the Windows Print Spooler (`winspool.drv` / `spoolsv.exe`) are separate OS subsystems without cross-subsystem transactional locking. This final check **minimizes** the race window to the sub-millisecond interval between `CM_Get_DevNode_Status` returning and `SetDefaultPrinterW` completing; it **cannot** make USB presence check and default printer switching an atomic transaction.
2. **Behavior When Disconnected Immediately After Validation or After `SetDefaultPrinterW`**:
   - If the USB cable is physically disconnected after the final `CM_Get_DevNode_Status` check passes, `SetDefaultPrinterW` may still succeed (because Windows allows setting an installed local queue as the default printer even while offline).
   - Immediately thereafter, the kernel emits `DBT_DEVICEREMOVECOMPLETE` / `DBT_DEVNODES_CHANGED`, which increments `DetectionGeneration`, cancels any remaining work, and transitions the state machine to **`IDLE`**.
   - Per the approved disconnect policy (`WP-07`), transitioning to `IDLE` retains the current Windows Default Printer and never selects an arbitrary fallback printer.

---

## 9. Default Printer Switching, Verification, and Print Job Routing Boundary

### 9.1 Nine Mandatory Preconditions for Switching (`[DESIGN REQUIREMENT]`)

`SetDefaultPrinterW` may be called if and only if **ALL 9** preconditions are true:

1. **Stage A Root Count == 1**: Exactly one present physical Canon G2010 root node (`^USB\\VID_04A9&PID_183A\\[^\\]+$`) exists (`NEW-H-01`).
2. **Stage B Hardware Serial Valid**: `<SERIAL>` matches `^[A-Za-z0-9]{4,32}$` with no `&`.
3. **Registration Exists & Is `VERIFIED`**: `<SERIAL>` is present in the current `ConfigurationSnapshot` with `VerificationStatus == VERIFIED` (Section 6.1).
4. **4-Layer PnP Hierarchy & `ContainerId` Verified**: Root $\rightarrow$ `MI_01` $\rightarrow$ `USBPRINT` $\rightarrow$ `SWD\PRINTENUM` are all `DN_STARTED` and share the same `ContainerId`.
5. **Dual-Corroborated Single-Port Match**: `USBPRINT` port suffix matches `GUID_DEVINTERFACE_USBPRINT` Registry `Port Number`, and exactly one non-pooled Spooler queue is bound to that `USB00x` port.
6. **Queue Ownership & Name Consistency (`NEW-H-03`, `NEW-M-08`)**: The resolved Spooler queue name matches `registration.OwnedQueueName` and is not owned by any other registered serial.
7. **Queue Online (`NEW-M-01`)**: `WorkOffline == False` and the queue is not pending deletion.
8. **Generation & Presence Freshness**: `DetectionGeneration` and `ConfigGeneration` match the current coordinator values, and final `CM_Get_DevNode_Status` confirms `DN_STARTED`.
9. **Application Operational State**: Application is not `PAUSED`, not in `MULTIPLE_DEVICES_BLOCKED`, and configuration is not in corrupt quarantine.

### 9.2 Dynamic Two-Call `GetDefaultPrinterW` Buffer Sizing (`[DESIGN REQUIREMENT]`, `Section 6`)

`DefaultPrinterSwitchingService` and `WinSpoolGateway` MUST NOT use an arbitrary fixed-length buffer for `GetDefaultPrinterW`. They must implement the standard Win32 dynamic two-call pattern:

1. **Call 1 (Query Required Buffer Size)**:
   - Initialize `uint pcchBuffer = 0`.
   - Call `GetDefaultPrinterW(null, ref pcchBuffer)`.
   - If the call fails with `Marshal.GetLastWin32Error() == ERROR_FILE_NOT_FOUND` (`2`), no default printer is currently configured in Windows (return `null` / empty default printer).
   - If it fails with `ERROR_INSUFFICIENT_BUFFER` (`122`) and `pcchBuffer > 0`, allocate a `char[] buffer = new char[pcchBuffer]`.
2. **Call 2 (Retrieve Printer Name)**:
   - Call `GetDefaultPrinterW(buffer, ref pcchBuffer)`.
   - If it returns `false` (e.g., buffer size changed concurrently or Spooler RPC error), retry the two-call sequence once; if still failing, capture `Marshal.GetLastWin32Error()` and return a typed failure (`SpoolerReadDefaultFailed`).
   - Extract the null-terminated string `new string(buffer, 0, (int)pcchBuffer - 1)`.

### 9.3 Switching & Read-Back Verification Sequence (`[DESIGN REQUIREMENT]`)

1. **Read-Before**: Call dynamic `GetDefaultPrinterW` $\rightarrow$ `DefaultPrinterBefore`.
2. **Idempotent No-Op Check**: If `string.Equals(DefaultPrinterBefore, verifiedQueueName, OrdinalIgnoreCase)`, make **`0`** calls to `SetDefaultPrinterW`, log `ALREADY_DEFAULT`, and transition to `ACTIVE`.
3. **Dry-Run Gate**: If `IsDryRunEnabled == true`, log `[DRY RUN] Would call SetDefaultPrinterW` (`0` actual calls) and transition to `ACTIVE (DRY RUN)`.
4. **Execute Switch**: Call `SetDefaultPrinterW(verifiedQueueName)`. If `false`, record `Marshal.GetLastWin32Error()`, transition to `SWITCH_FAILED`, and abort.
5. **Independent Read-Back Verification**: Call dynamic `GetDefaultPrinterW` $\rightarrow$ `DefaultPrinterAfter`.
   - If `!string.Equals(DefaultPrinterAfter, verifiedQueueName, OrdinalIgnoreCase)`, transition to **`SWITCH_FAILED`** (`DEFAULT_PRINTER_READBACK_MISMATCH`) and never claim success.
6. **Non-Blocking Broadcast (`Finding M-03`)**:
   - Invoke `SendMessageTimeoutW(HWND_BROADCAST, WM_SETTINGCHANGE, IntPtr.Zero, "windows", SMTO_ABORTIFHUNG | SMTO_NORMAL, 500, out _)`.
   - If the 500 ms broadcast times out due to an unresponsive third-party desktop app, log a non-fatal warning; do **not** fail the switch because post-switch `GetDefaultPrinterW` already verified the OS state (`AC-13`).

### 9.4 Print Job Routing Boundary & User Experience (`[DESIGN REQUIREMENT]`, `Finding NEW-M-03`)

- **Technical Boundary**: `SetDefaultPrinterW` updates the per-user default printer pointer in `HKCU\Software\Microsoft\Windows NT\CurrentVersion\Windows\Device`. It **does not** reroute print jobs already submitted to the Windows Print Spooler, and it **does not** force third-party applications (e.g., Word, Acrobat, Chrome) that already opened a Print dialog before the switch completed to change their currently selected printer dropdown.
- **Mandatory UX Controls**:
  1. While in `DEVICE_DETECTED` or `RESOLVING`, the Main Window and System Tray tooltip MUST display **`Resolving Printer — Do Not Print Yet`**.
  2. While in `SWITCHING`, the Main Window and System Tray tooltip MUST display **`Switching Printer — Please Wait`**.
  3. Only after `GetDefaultPrinterW` read-back succeeds does the UI display **`Active — Ready to Print (<RoomName> / <QueueName>)`** and emit the completion notification.
  4. The UI status panel and Thai User Manual must instruct teachers: *"Wait for the green 'Active' notification after plugging in the USB cable before clicking Print. If a Print dialog was already open in your application, close and reopen the Print dialog (or verify the selected printer name) before printing."*

---

## 10. Windows Policy Interaction and External Drift Detection

### 10.1 Read-Only `LegacyDefaultPrinterMode` Inspection (`[DESIGN REQUIREMENT]`, `Findings H-03, NEW-M-05`)

On startup, before each switch, and when `WM_SETTINGCHANGE` is received, `IWindowsPrinterPolicyInspector` performs a **strictly read-only** query of `HKCU\Software\Microsoft\Windows NT\CurrentVersion\Windows` for value `LegacyDefaultPrinterMode`:

| Observed Registry Value | Classification | Required Application Behavior |
|---|---|---|
| `1` (`REG_DWORD`) | `USER_MANAGED_DEFAULT (1)` (`[VERIFIED]` on host PC) | Normal operation; Windows automatic default printer management is OFF. |
| `0` (`REG_DWORD`) | `WINDOWS_MANAGED_DEFAULT_ENABLED (0)` | Log `POLICY_WARNING` and display a persistent warning banner in the UI: *"Windows setting 'Let Windows manage my default printer' is ON. Windows may change the default printer when you print to PDF or another queue."* **Never modify the Registry.** |
| Value Missing / `null` | `MISSING REGISTRY VALUE — REQUIRES WINDOWS VERSION VALIDATION` (`NEW-M-05`) | Do not silently assume `0` or `1`. Classify explicitly as `MISSING REGISTRY VALUE — REQUIRES WINDOWS VERSION VALIDATION`, log the state, and display a caution notice advising the user to verify in Windows Settings $\rightarrow$ Printers & scanners that *"Let Windows manage my default printer"* is turned Off. **Never write to the Registry.** |
| Registry Read Error / Access Denied | `POLICY_STATE_UNKNOWN` | Log the error code and display `Policy Status: Unknown`. |

### 10.2 External Default Printer Drift Detection While `ACTIVE` (`[DESIGN REQUIREMENT]`, `Findings NEW-M-05, NEW-M-08`)

Because an external application, user action in Windows Settings, or Windows policy (`LegacyDefaultPrinterMode == 0`) can change the Default Printer while the Canon G2010 remains plugged in, relying on `WM_SETTINGCHANGE` alone is insufficient (some tools modify `HKCU` without broadcasting `WM_SETTINGCHANGE`).

Therefore, while in the **`ACTIVE`** state, `ActiveStateDriftMonitor` MUST use two complementary mechanisms:
1. **Immediate Event Hook**: Whenever `WndProc` receives `WM_SETTINGCHANGE`, enqueue a drift verification check on `DeviceChangeCoordinator`.
2. **Periodic Verification Poll**: Every **`15 seconds`** while `ACTIVE`, call dynamic `GetDefaultPrinterW` (and verify the physical root device is still `DN_STARTED`).
3. **Drift Response**:
   - If the physical device is still connected (`DN_STARTED`), `Active` room registration is still `VERIFIED`, **but** `GetDefaultPrinterW` now returns a different queue name (`CurrentDefault != ActiveVerifiedQueue`):
   - Immediately exit `ACTIVE` and transition to **`SWITCH_FAILED`** with reason **`EXTERNAL_DEFAULT_PRINTER_DRIFT`** (so the UI never falsely claims the classroom printer is still the Default Printer).
   - Display a notification: *"Default printer was changed externally to '<CurrentDefault>'. Click 'Re-Apply Room Printer' in School Printer Auto Switch to restore '<ActiveVerifiedQueue>'."*

---

## 11. Multiple-Device Safety (`WP-06`)

### 11.1 Strict Multi-Device Blocking Invariant (`[DESIGN REQUIREMENT]`, `Finding NEW-H-01`)

$$\text{PresentPhysicalRootCount} > 1 \implies \text{State} = \texttt{MULTIPLE\_DEVICES\_BLOCKED} \land \text{Calls}(\texttt{SetDefaultPrinterW}) = 0$$

- **How Physical Roots Are Counted**: `PhysicalRootCounter` counts all present devnodes matching `^USB\\VID_04A9&PID_183A\\[^\\]+$` (`CM_GETIDLIST_FILTER_PRESENT` + `DN_STARTED`).
- **What Is Included in the Count**:
  - Valid registered Canon G2010 physical units.
  - Valid unregistered or `UNVERIFIED_OFFLINE` Canon G2010 physical units.
  - Physical Canon G2010 units with missing, corrupted, or duplicate serial descriptors that Windows enumerated with a synthesized `&` third segment (`USB\VID_04A9&PID_183A\6&...`).
- **What Is Excluded from the Count**:
  - Multi-interface child nodes (`USB\VID_04A9&PID_183A&MI_00\...` and `USB\VID_04A9&PID_183A&MI_01\...`).
  - Disconnected/phantom historical PnP records (`Present == False`).
  - Non-G2010 printers (e.g., `EPSON L3210 Series` on `USB002` or `Canon G3000 series`).
- **Recovery from `MULTIPLE_DEVICES_BLOCKED`**:
  - No first-device, last-device, or previously-active fallback is permitted.
  - When a `WM_DEVICECHANGE` removal event occurs, the coordinator increments `DetectionGeneration`, runs the `800 ms` debounce, and executes a fresh Stage A + Stage B scan. Switching is allowed only after the fresh scan confirms `PresentPhysicalRootCount == 1` and all 9 preconditions pass.

---

## 12. Failure Handling and Spooler Error Classification

### 12.1 Operation-Specific Spooler & Win32 Error Classification (`[DESIGN REQUIREMENT]`, `Findings NEW-M-01, Section 6`)

Win32 error codes from `winspool.drv` (`EnumPrintersW`, `GetDefaultPrinterW`, `SetDefaultPrinterW`) MUST be evaluated in the context of the specific API call rather than treated as universal constants:

| Win32 API Operation | Win32 Error Code (Dec / Hex) | Meaning in Context of This Operation | Classification | Required Action |
|---|---|---|---|---|
| `EnumPrintersW` / `GetDefaultPrinterW` / `SetDefaultPrinterW` | `ERROR_INSUFFICIENT_BUFFER` (`122` / `0x7A`) | Caller buffer too small (`pcbNeeded` / `pcchBuffer` returned required size) | **Internal Buffer Resize** | Allocate buffer of required size and immediately invoke the second call (up to 2 resize attempts). |
| `EnumPrintersW` / `GetDefaultPrinterW` / `SetDefaultPrinterW` | `RPC_S_SERVER_UNAVAILABLE` (`1722` / `0x6BA`), `RPC_S_CALL_FAILED_DNE` (`1727` / `0x6BF`) | Print Spooler service (`spoolsv.exe`) is stopped or restarting | **Transient Spooler Unavailability** | Log Win32 code; if inside `RESOLVING`, retry up to remaining bounded polls (`6 x 500 ms`); if still failing or during `SWITCHING`, transition to **`SWITCH_FAILED`** (`SPOOLER_SERVICE_UNAVAILABLE`). |
| `EnumPrintersW` / `SetDefaultPrinterW` | `RPC_S_CALL_FAILED` (`1726` / `0x6BE`) | RPC call failed mid-execution (Spooler crashed during call) | **Ambiguous RPC Failure** | Log `1726`; for `SetDefaultPrinterW`, do **not** blindly re-invoke without first calling `GetDefaultPrinterW` after `500 ms` to check if the change actually took effect; if Spooler remains down, transition to **`SWITCH_FAILED`**. |
| `GetDefaultPrinterW` | `ERROR_FILE_NOT_FOUND` (`2` / `0x02`) | No default printer is currently set in `HKCU` | **No Current Default Printer** | Treat `DefaultPrinterBefore = null` (valid initial state before switching); if returned *after* `SetDefaultPrinterW`, transition to **`SWITCH_FAILED`** (`READBACK_NO_DEFAULT`). |
| `SetDefaultPrinterW` | `ERROR_INVALID_PRINTER_NAME` (`1801` / `0x709`), `ERROR_PRINTER_DELETED` (`1905` / `0x771`) | Target queue was deleted or renamed right before switch | **Permanent Queue Invalidity** | Do **not** retry `SetDefaultPrinterW` with the invalid name; log error code and transition immediately to **`SWITCH_FAILED`** (`TARGET_QUEUE_INVALID_OR_DELETED`). |
| `SetDefaultPrinterW` / `EnumPrintersW` | `ERROR_ACCESS_DENIED` (`5` / `0x05`) | User session lacks permission to access queue or `HKCU` key | **Permanent Permission Failure** | Do **not** retry; log error `5` and transition immediately to **`SWITCH_FAILED`** (`SPOOLER_ACCESS_DENIED`). |
| Any `winspool.drv` call | Any other non-zero Win32 error | Unexpected Spooler failure | **Unclassified Spooler Failure** | Fail closed (do not retry blindly); log exact API name + decimal/hex Win32 error code and transition to **`SWITCH_FAILED`**. |

---

## 13. Configuration Integrity, Backup Validation, and Recovery (`WP-09`)

### 13.1 Configuration Schema (`%AppData%\SchoolPrinterAutoSwitch\printers.json`) (`[DESIGN REQUIREMENT]`)

```json
{
  "schemaVersion": 2,
  "configGeneration": 1,
  "updatedAtUtc": "2026-11-20T12:40:00Z",
  "registrations": [
    {
      "usbSerial": "9FDE37",
      "roomName": "ห้อง ป.2",
      "ownedQueueName": "Canon ห้องป.2",
      "verificationStatus": "VERIFIED",
      "lastVerifiedQueueName": "Canon ห้องป.2",
      "lastVerifiedPort": "USB001",
      "containerId": "975cd6b2-057f-55d3-8634-9c9e89021321",
      "registeredAtUtc": "2026-11-20T12:40:00Z",
      "lastVerifiedAtUtc": "2026-11-20T12:40:00Z"
    }
  ]
}
```

### 13.2 Atomic Save & Corrupt-File Quarantine Protocol (`[DESIGN REQUIREMENT]`, `Finding L-01`)

1. **Serialized Persistence Lock**: All disk writes and backup restores acquire an in-process file-operation mutex inside `JsonConfigurationStore` (never held during PnP/Spooler calls).
2. **Pre-Save Validation**: Validate `schemaVersion == 2`, valid alphanumeric `usbSerial` (`4–32` chars, no `&`), non-empty `roomName`, non-empty `ownedQueueName`, valid `verificationStatus` (`VERIFIED` or `UNVERIFIED_OFFLINE`), and 100% uniqueness of `usbSerial`, `roomName` (case-insensitive), and `ownedQueueName` (case-insensitive) across all entries.
3. **Write-Through & Read-Back**: Write UTF-8 JSON to `printers.json.tmp`, call `FileStream.Flush(flushToDisk: true)`, close the stream, and re-open/deserialize `printers.json.tmp` through the full validator.
4. **Backup & Atomic Replace**: If an existing valid `printers.json` exists, copy it to `printers.json.bak` (`overwrite: true`), then atomically replace `printers.json` with `printers.json.tmp`.
5. **Corrupt Configuration Quarantine**:
   - If `printers.json` fails JSON parsing or schema/uniqueness validation on startup:
     - **Never overwrite `printers.json` with an empty list.**
     - Move `printers.json` to `printers.corrupted.<yyyyMMdd-HHmmss>.json`.
     - Enter a configuration error banner state in the UI and block automatic switching until the user explicitly chooses to restore from a validated backup or re-register.

### 13.3 Safe Backup Restore Validation (`[DESIGN REQUIREMENT]`, `Finding NEW-M-06`)

When the user clicks **"Restore from Backup (`printers.json.bak`)"**, the application MUST NOT blindly copy `printers.json.bak` over `printers.json`. It must execute this 7-step verification:

1. Verify `printers.json.bak` exists and is non-empty.
2. Read and parse `printers.json.bak` using `System.Text.Json` (strict mode, no trailing garbage).
3. Validate `schemaVersion` compatibility (`schemaVersion == 2`, or explicit migration from `1`).
4. Validate every registration record's required fields (`usbSerial`, `roomName`, `ownedQueueName`, `verificationStatus`) and data types.
5. Validate that the backup contains **zero duplicate `usbSerial`s**, **zero duplicate `roomName`s** (case-insensitive), and **zero duplicate `ownedQueueName`s** (case-insensitive).
6. **Failure Rule**: If `printers.json.bak` fails any check in Steps 1–5:
   - **Reject the restore operation.**
   - Do **not** overwrite the current `printers.json` or in-memory state.
   - Copy the invalid backup to `printers.bak.corrupted.<yyyyMMdd-HHmmss>.json`, log `BACKUP_RESTORE_REJECTED`, and display the exact validation error to the user.
7. **Success Rule**: Only after `printers.json.bak` passes all validations, write it via the `.tmp` write-through protocol to `printers.json`, increment `ConfigGeneration` and `DetectionGeneration`, log `BACKUP_RESTORE_VERIFIED`, and trigger a fresh coordinator scan.

---

## 14. Logging and Bounded Log Retention (`WP-09`)

### 14.1 Structured Diagnostic Log Content (`[DESIGN REQUIREMENT]`, `Findings NEW-H-02, Section 6`)

Logs are written to `%AppData%\SchoolPrinterAutoSwitch\logs\app-<yyyyMMdd>.log` (UTF-8 JSON Lines) with `FileShare.Read`:
- Every entry includes: `timestampUtc`, `detectionGen`, `configGen`, `eventType`, `stateFrom`, `stateTo`, `presentPhysicalRootCount`, `usbSerial`, `rootInstanceId`, `mi01InstanceId`, `usbPrintInstanceId`, `printQueueInstanceId`, `containerId`, `resolvedPort`, `resolvedQueueName`, `ownedQueueName`, `roomName`, `verificationStatus`, `workOffline`, `defaultPrinterBefore`, `defaultPrinterAfter`, `cfgMgrConfigRetHex`, `cfgMgrConfigRetDec`, `win32ErrorCode`, and `message`.
- **No False Success**: `SWITCH_VERIFIED` is logged only after post-switch `GetDefaultPrinterW` matches.

### 14.2 Bounded Log Retention & Active-File Protection (`[DESIGN REQUIREMENT]`, `Finding NEW-L-02`)

To prevent unbounded disk growth over multi-year school operation:
1. **Retention Limits**:
   - Retain daily log files (`app-<yyyyMMdd>.log`) for a maximum of **`30 days`**, AND
   - Enforce a maximum total log directory size of **`50 MB`** across all closed historical `app-*.log` files.
2. **Active Log File Protection Invariant**:
   - Rotation and retention cleanup run on application startup (after opening today's active log file) and at midnight rollover.
   - Cleanup MUST **exclude the currently open active log file** (by exact full path and open file handle) so the active log is never deleted, truncated, or locked during rotation.
3. **Cleanup Procedure & Error Handling**:
   - Enumerate closed `app-*.log` files in `%AppData%\SchoolPrinterAutoSwitch\logs\`, sorted oldest-first by filename date / `LastWriteTimeUtc`.
   - Delete closed files older than 30 days; then, if total size of remaining closed log files plus the active file exceeds `50 MB`, delete the oldest closed files one by one until total directory size is $\le 50\text{ MB}$ (or only the active file remains).
   - If deleting an old log file throws `IOException` or `UnauthorizedAccessException` (e.g., a teacher opened an old log in an external viewer), catch the exception, record a non-fatal `LOG_RETENTION_CLEANUP_WARNING` entry in the active log, and continue normal application operation without crashing.

---

## 15. System Tray and User Experience (`WP-08`)

- **Tray Icon & Tooltip**: Continuously reflects the exact current state from Section 7.1 (`Idle`, `Resolving Printer`, `Switching Printer`, `Active — Room: <Room> (<Queue>)`, `Blocked — Multiple Printers`, `Action Needed — Unregistered/Unverified`, `Error — Switch Failed`, `Paused`).
- **Context Menu**:
  1. `Open Main Status Window`
  2. `Open Room Registration (Live & Historical PnP)`
  3. `Open Diagnostics & Logs`
  4. `Re-Verify Current Printer Now`
  5. `Pause / Resume Automatic Switching`
  6. `Exit School Printer Auto Switch`
- **Notification Truthfulness**:
  - Never emit a "Ready to Print" notification during `DEVICE_DETECTED`, `RESOLVING`, or `SWITCHING`.
  - Include the explicit reminder during `RESOLVING`/`SWITCHING`: *"Wait for Active status before printing"* (`NEW-M-03`).

---

## 16. Startup and Single-Instance Behavior (`WP-10`)

### 16.1 Single-Instance Mutex, `AbandonedMutexException`, and Ready-Handshake (`[DESIGN REQUIREMENT]`, `Finding NEW-M-05`)

To prevent two instances from running concurrent `DeviceChangeCoordinator` loops or dropping activation signals during simultaneous startup:

1. **Named Kernel Objects (Per-User Session Scope `Local\`)**:
   - Mutex: `Local\SchoolPrinterAutoSwitch_SingleInstance_Mutex`
   - Ready Event (`ManualResetEvent`): `Local\SchoolPrinterAutoSwitch_InstanceReady_Event`
   - Activate Request Event (`AutoResetEvent`): `Local\SchoolPrinterAutoSwitch_ActivateWindow_Event`
2. **First Instance Initialization Sequence & Crash Recovery**:
   - Create/open the named Mutex and call `mutex.WaitOne(0)`.
   - **Abandoned Mutex Recovery**: Catch `AbandonedMutexException`. If caught, the previous process crashed without releasing the mutex; treat `AbandonedMutexException` as **successfully acquired mutex ownership**, log `ABANDONED_MUTEX_RECOVERED`, and continue initialization.
   - When mutex ownership is acquired:
     1. Create `ActivateWindow_Event` and start the background listener thread that marshals window-activation requests to `Application.Current.Dispatcher`.
     2. Initialize the WPF `MainWindow` / `HwndSource` and System Tray icon.
     3. Call `InstanceReady_Event.Set()` to signal that the first instance's listener is active and ready.
3. **Second Instance Startup & Bounded Handshake**:
   - If `mutex.WaitOne(0)` returns `false`, another instance holds the mutex.
   - Open/wait on `InstanceReady_Event.WaitOne(TimeSpan.FromMilliseconds(3000))` so that if Instance 2 started 5 ms after Instance 1, Instance 2 waits for Instance 1 to finish registering its `ActivateWindow_Event` listener before signaling!
   - Once `InstanceReady_Event` is signaled, call `ActivateWindow_Event.Set()` to bring Instance 1's Main Window to the foreground and exit Instance 2 cleanly (`ExitCode = 0`).
   - If `InstanceReady_Event` times out after `3,000 ms` (indicating Instance 1 is hung during startup), display a clear user message (`"School Printer Auto Switch is already starting or not responding."`) and exit without starting a second coordinator.

---

## 17. Work Packages (`WP-01` through `WP-10`)

| Work Package | Scope Summary in Version 1.2 | Key Consolidated Findings Closed |
|---|---|---|
| **WP-01 — Project Foundation** | `.NET 10 LTS` (`net10.0-windows`) WPF + WinForms `NotifyIcon` solution architecture, DI interfaces (`IPnpDeviceEnumerator`, `IPrintSpoolerGateway`, `IWindowsPrinterPolicyInspector`, `IRoomRegistryStore`), and Dry Run mode. Requires Gate 2 `.NET 10 SDK` installation. | `H-01`, `M-02` |
| **WP-02 — USB Device Detection** | `HwndSource` `WM_DEVICECHANGE` hook posting non-blocking signals to `DeviceChangeCoordinator` with `DetectionGeneration`, `800 ms` debounce (`2,500 ms` cap), and `6 x 500 ms` readiness retries. | `H-02`, `NEW-M-02` |
| **WP-03 — PnP Enumeration & Identity Resolution** | `CfgMgr32.dll` top-down ID list discovery (`CM_Get_Device_ID_List_SizeW`, `CM_Get_Device_ID_ListW`, `CM_LOCATE_DEVNODE_NORMAL`/`PHANTOM`), Stage A physical root counting (`^USB\\VID_04A9&PID_183A\\[^\\]+$`), Stage B serial validation, 4-layer hierarchy walk, `CONFIGRET` hex/dec logging, and mid-traversal `CR_NO_SUCH_DEVNODE` handling. | `M-02`, `M-05`, `NEW-H-01`, `NEW-H-02` |
| **WP-04 — Room Registration UI** | Live vs. Historical (`OFFLINE`) PnP views, `VERIFIED` vs. `UNVERIFIED_OFFLINE` workflow, `OwnedQueueName` uniqueness, queue rename/rebinding confirmation dialog, and immutable `ConfigGeneration` snapshots. | `M-01`, `M-04`, `NEW-H-03`, `NEW-M-04`, `NEW-M-07` |
| **WP-05 — Default Printer Switching & Policy Monitor** | 9 switching preconditions, fail-closed `WorkOffline` blocking (`0` switch calls), dynamic two-call `GetDefaultPrinterW` buffer sizing, `SetDefaultPrinterW` + read-back verification, `SendMessageTimeoutW` (`500 ms`), read-only `LegacyDefaultPrinterMode` (`1` / `0` / `MISSING`), and `ActiveStateDriftMonitor`. | `H-03`, `M-03`, `M-05`, `NEW-M-01`, `NEW-M-02`, `NEW-M-03`, `NEW-M-05`, `NEW-M-08` |
| **WP-06 — Multiple Device Safety** | Stage A root counting before serial validation so any $\ge 2$ present physical Canon G2010 root devnodes (including synthesized `&` IDs) enter `MULTIPLE_DEVICES_BLOCKED` with `0` `SetDefaultPrinterW` calls. | `NEW-H-01` |
| **WP-07 — Disconnect & Spooler Fault Handling** | Generation-based cancellation on removal, retain-current-default on disconnect, and per-operation Win32 Spooler error classification (`122`, `1722`, `1726`, `1727`, `2`, `1801`, `1905`, `5`). | `M-05`, `NEW-M-01`, `NEW-M-02` |
| **WP-08 — System Tray & Print Job Routing UX** | System Tray icon, context menu, truthful status progression (`Resolving Printer` $\rightarrow$ `Switching Printer` $\rightarrow$ `Active`), and print-dialog boundary guidance. | `NEW-M-03` |
| **WP-09 — Configuration, Backup Validation & Log Retention** | Schema v2 `printers.json`, `.tmp` flush + read-back, `.bak` preservation, 7-step backup restore validation (`NEW-M-06`), `.corrupted.<ts>.json` quarantine, and 30-day / 50 MB log retention protecting the active log file (`NEW-L-02`). | `L-01`, `NEW-M-06`, `NEW-L-02` |
| **WP-10 — Startup & Single-Instance Lifecycle** | Per-user `Local\` Mutex with `AbandonedMutexException` recovery, `InstanceReady_Event` ready-handshake before `ActivateWindow_Event` signaling, optional `HKCU` Run startup toggle, and clean resource teardown. | `L-02`, `NEW-M-05` |

---

## 18. Acceptance Criteria (`AC-01` through `AC-20`)

Every acceptance criterion specifies all 8 required verification fields (`[DESIGN REQUIREMENT]`).

### AC-01 — Project Build, Architecture Separation & Toolchain Gate (`H-01`)
1. **Unique AC ID**: `AC-01`
2. **Requirement**: Solution builds and passes automated tests under `.NET 10 SDK` (after Gate 2 approval), enforces clean layer separation, and supports Dry Run mode.
3. **Preconditions**: Gate 2 approved; `.NET 10 SDK` installed.
4. **Test Procedure**: Execute `dotnet build -c Release` and `dotnet test`; run reflection test verifying UI layer does not directly P/Invoke `CfgMgr32.dll` or `winspool.drv`; run pipeline in Dry Run mode.
5. **Expected Result**: Exit code `0`; zero direct P/Invoke references in UI namespace; `SetDefaultPrinterW` call count = `0` in Dry Run mode.
6. **Explicit Failure Condition**: Any build error, UI-to-P/Invoke coupling, or live Spooler call during Dry Run.
7. **Evidence Required**: CLI build/test log and dependency assertion output.
8. **Verification Category**: Automated Testing (Gate 3 — No physical hardware required).

### AC-02 — Stage A Root Counting: Valid + Synthesized-ID Simultaneous Connection (`NEW-H-01`)
1. **Unique AC ID**: `AC-02`
2. **Requirement**: Connecting one valid Canon G2010 (`USB\VID_04A9&PID_183A\9FDE37`) and one Canon G2010 with a hub-synthesized `&` root ID (`USB\VID_04A9&PID_183A\6&13E0CE75&0&3`) simultaneously must count `2` physical roots and enter `MULTIPLE_DEVICES_BLOCKED`.
3. **Preconditions**: Mock `IPnpDeviceEnumerator` configured with all 6 required test fixtures from Section 5 (`NEW-H-01`).
4. **Test Procedure**: Run `PhysicalRootCounter` and `DeviceChangeCoordinator` against: (1) 1 valid root, (2) 2 valid roots, (3) 1 valid root + 1 synthesized-ID root, (4) 1 invalid/synthesized root alone, (5) 1 valid root + its `MI_00`/`MI_01` children, and (6) 6 phantom/offline roots only.
5. **Expected Result**: Cases (2) and (3) report `PresentPhysicalRootCount == 2`, enter `MULTIPLE_DEVICES_BLOCKED`, and make `0` `SetDefaultPrinterW` calls; Case (4) reports `1` root and fails Stage B to `IDENTITY_UNRESOLVED` (`0` switch calls); Case (5) reports `1` root; Case (6) reports `0` present roots (`IDLE`).
6. **Explicit Failure Condition**: Case (3) reporting only `1` root device or calling `SetDefaultPrinterW`.
7. **Evidence Required**: Unit test execution report covering all 6 fixtures.
8. **Verification Category**: Design Verification & Automated Unit Testing (Gate 3).

### AC-03 — `MI_00` / `MI_01` Child Exclusion from Physical Root Count (`NEW-H-01`)
1. **Unique AC ID**: `AC-03`
2. **Requirement**: Composite interface child nodes (`USB\VID_04A9&PID_183A&MI_00\...` and `MI_01\...`) must never be counted as separate physical root devices.
3. **Preconditions**: Mock PnP device list containing 1 root node `USB\VID_04A9&PID_183A\9FDE37` plus its `MI_00` and `MI_01` child nodes, all marked `Present == True`.
4. **Test Procedure**: Execute Stage A root counter and full resolution pipeline.
5. **Expected Result**: `PresentPhysicalRootCount == 1`; pipeline proceeds to Stage B for `9FDE37`.
6. **Explicit Failure Condition**: `PresentPhysicalRootCount > 1` or false `MULTIPLE_DEVICES_BLOCKED`.
7. **Evidence Required**: Unit test assertion log.
8. **Verification Category**: Design Verification & Automated Unit Testing (Gate 3).

### AC-04 — Complete `CfgMgr32.dll` Present vs. Phantom Enumeration & `CONFIGRET` Logging (`M-02`, `NEW-H-02`)
1. **Unique AC ID**: `AC-04`
2. **Requirement**: `IPnpDeviceEnumerator` must separate present devices (`CM_GETIDLIST_FILTER_PRESENT` + `CM_LOCATE_DEVNODE_NORMAL`) from offline historical devices (`CM_LOCATE_DEVNODE_PHANTOM`), and log `CfgMgr32` failures using actual `CONFIGRET` hex and decimal codes rather than `Marshal.GetLastWin32Error()`.
3. **Preconditions**: Simulated `CfgMgr32` adapter returning 1 present device, 5 phantom devices, and injected `CONFIGRET` errors (`CR_BUFFER_SMALL = 0x1A`, `CR_NO_SUCH_DEVNODE = 0x0D`).
4. **Test Procedure**: Query live vs. offline devices and trigger a simulated `CfgMgr32` failure.
5. **Expected Result**: Live query returns only the 1 present device; historical query badges the 5 phantom devices as `OFFLINE`; `CR_BUFFER_SMALL` resizes and succeeds; failure log records `cfgMgrConfigRetHex: "0x0000000D"` and `cfgMgrConfigRetDec: 13`.
6. **Explicit Failure Condition**: Phantom device counted as live, or `Marshal.GetLastWin32Error()` used for `CfgMgr32` error reporting.
7. **Evidence Required**: Unit test & structured log assertion output.
8. **Verification Category**: Design Verification & Automated Unit Testing (Gate 3).

### AC-05 — Mid-Traversal PnP Device Removal Race Safety (`H-02`, `NEW-H-02`)
1. **Unique AC ID**: `AC-05`
2. **Requirement**: If a device disappears while `CM_Get_Child`, `CM_Get_Sibling`, or `CM_Get_DevNode_PropertyW` is traversing the 4-layer PnP tree (`CR_NO_SUCH_DEVNODE = 0x0D`), traversal must abort cleanly without throwing an unhandled exception or switching.
3. **Preconditions**: Mock `IPnpDeviceEnumerator` configured to return `CR_NO_SUCH_DEVNODE` when querying the `USBPRINT` child of `MI_01`, followed by `0` present root devices on the next poll.
4. **Test Procedure**: Trigger device resolution and inject `CR_NO_SUCH_DEVNODE` mid-walk.
5. **Expected Result**: Walk aborts cleanly, logs `CR_NO_SUCH_DEVNODE (0x0000000D / 13)`, transitions to `IDLE` on removal, and makes `0` `SetDefaultPrinterW` calls.
6. **Explicit Failure Condition**: Unhandled exception, hang, or `SetDefaultPrinterW` invocation.
7. **Evidence Required**: Fault-injection integration test result.
8. **Verification Category**: Design Verification & Automated Integration Testing (Gate 3).

### AC-06 — Cross-Registration Queue Ownership Collision Prevention (`NEW-H-03`)
1. **Unique AC ID**: `AC-06`
2. **Requirement**: If connected physical `Serial B` resolves to a Windows Print Spooler queue that is already registered as `OwnedQueueName` for `Serial A` in `printers.json`, the application must fail closed with `IDENTITY_UNRESOLVED` (`QUEUE_COLLISION_WITH_REGISTERED_ROOM`) and make `0` `SetDefaultPrinterW` calls.
3. **Preconditions**: `printers.json` contains `Serial A` (`9FDE37` $\rightarrow$ Room P.2, `OwnedQueueName = "Canon ห้องป.2"`) and `Serial B` (`25473A` $\rightarrow$ Room P.3, `OwnedQueueName = "Canon G2010 series (Copy 1)"`). Mock PnP/Spooler maps `Serial B` to `USB001` and queue `"Canon ห้องป.2"`.
4. **Test Procedure**: Simulate connection of `Serial B`.
5. **Expected Result**: State transitions to `IDENTITY_UNRESOLVED`; log records `QUEUE_COLLISION_WITH_REGISTERED_ROOM`; `SetDefaultPrinterW` call count = `0`; existing Default Printer remains unchanged.
6. **Explicit Failure Condition**: Calling `SetDefaultPrinterW("Canon ห้องป.2")` for `Serial B`.
7. **Evidence Required**: Automated integration test log.
8. **Verification Category**: Design Verification & Automated Integration Testing (Gate 3).

### AC-07 — Fail-Closed `WorkOffline` Handling (`M-05`, `NEW-M-01`)
1. **Unique AC ID**: `AC-07`
2. **Requirement**: When a resolved printer queue remains `WorkOffline == True` after all 6 bounded retry polls (`3,000 ms`), the application must fail closed: `SetDefaultPrinterW` call count must equal `0`, state must transition to `SWITCH_FAILED` (`QUEUE_WORK_OFFLINE`), and the previous Default Printer must be preserved.
3. **Preconditions**: Registered `VERIFIED` device connected; mock `IPrintSpoolerGateway` returns `PRINTER_ATTRIBUTE_WORK_OFFLINE` across all 6 retry polls.
4. **Test Procedure**: Run coordinator through debounce and all 6 retry polls.
5. **Expected Result**: `SetDefaultPrinterW` call count = `0`; state = `SWITCH_FAILED`; error code = `QUEUE_WORK_OFFLINE`; Default Printer unchanged.
6. **Explicit Failure Condition**: `SetDefaultPrinterW` call count $> 0$ or state entering `ACTIVE`.
7. **Evidence Required**: Integration test assertion verifying `SetDefaultPrinterW` call count == `0`.
8. **Verification Category**: Design Verification & Automated Integration Testing (Gate 3).

### AC-08 — Post-Validation / Post-Switch Disconnect Race Handling (`H-02`, `NEW-M-02`)
1. **Unique AC ID**: `AC-08`
2. **Requirement**: If a printer disconnects (a) before the final pre-switch presence check, `SetDefaultPrinterW` is not called (`0` calls); if it disconnects (b) in the non-transactional sub-millisecond window during/immediately after `SetDefaultPrinterW`, the subsequent removal event immediately transitions the state machine from `SWITCHING`/`ACTIVE` to `IDLE` while preserving the approved no-fallback disconnect policy.
3. **Preconditions**: Mock coordinator and Spooler with deterministic hook between final `CM_Get_DevNode_Status` and `SetDefaultPrinterW`.
4. **Test Procedure**: Execute Sub-test (a) disconnecting before final check, and Sub-test (b) disconnecting immediately after final check passes.
5. **Expected Result**: Sub-test (a) makes `0` `SetDefaultPrinterW` calls and enters `IDLE`. Sub-test (b) processes the queued removal signal (`Gen N+1`), exits `ACTIVE` to `IDLE`, makes `0` fallback switch calls on disconnect, and logs the sequence accurately.
6. **Explicit Failure Condition**: Staying stuck in `ACTIVE` after removal or switching to an arbitrary fallback printer.
7. **Evidence Required**: Concurrency integration test output.
8. **Verification Category**: Design Verification & Automated Integration Testing (Gate 3).

### AC-09 — Print Workflow Non-ACTIVE Transient States & User Guidance (`NEW-M-03`)
1. **Unique AC ID**: `AC-09`
2. **Requirement**: The UI and System Tray must display non-ACTIVE transient states (`Resolving Printer` during `DEVICE_DETECTED`/`RESOLVING` and `Switching Printer` during `SWITCHING`) and display `Active` only after `GetDefaultPrinterW` read-back succeeds.
3. **Preconditions**: Application running with observable UI/Tray state bindings.
4. **Test Procedure**: Step through arrival $\rightarrow$ debounce $\rightarrow$ retry $\rightarrow$ switch $\rightarrow$ read-back verification and inspect UI/Tray status text at each phase.
5. **Expected Result**: Status text is `Resolving Printer...` during `DEVICE_DETECTED`/`RESOLVING`, `Switching Printer...` during `SWITCHING`, and transitions to `Active — Ready to Print` only after `GetDefaultPrinterW` confirms the switch.
6. **Explicit Failure Condition**: Displaying `Active` before `GetDefaultPrinterW` read-back completes.
7. **Evidence Required**: ViewModel/Tray state transition test assertions.
8. **Verification Category**: Design Verification & Automated Unit/UI Testing (Gate 3).

### AC-10 — Concurrent Registration Edit, Delete, or Backup Restore During Active Scan (`NEW-M-04`)
1. **Unique AC ID**: `AC-10`
2. **Requirement**: Editing a registration, deleting a registration, or restoring a backup while a background scan is in `RESOLVING` must increment `ConfigGeneration`, cancel/invalidate the stale scan (`0` switches from stale config), and trigger a fresh scan using the new immutable `ConfigurationSnapshot`.
3. **Preconditions**: Scan in progress (`RESOLVING`, `DetectionGen = 1, ConfigGen = 1`) for `9FDE37`.
4. **Test Procedure**: Before retry poll #3 completes, execute: (a) edit room name, (b) delete `9FDE37` registration, and (c) restore backup on the UI/service thread.
5. **Expected Result**: In all 3 cases, the `ConfigGen = 1` scan aborts at the generation check (`0` `SetDefaultPrinterW` calls from `ConfigGen = 1`), and a new scan (`ConfigGen = 2`) evaluates the updated snapshot (transitioning to `UNKNOWN_DEVICE` in case b).
6. **Explicit Failure Condition**: Stale scan switching the default printer based on deleted or outdated registration data, or thread deadlock.
7. **Evidence Required**: Multi-threaded concurrency test results.
8. **Verification Category**: Design Verification & Automated Integration Testing (Gate 3).

### AC-11 — Invalidation of `ACTIVE` State When Active Registration Is Edited or Deleted (`NEW-M-07`)
1. **Unique AC ID**: `AC-11`
2. **Requirement**: If the currently `ACTIVE` device's registration is edited or deleted by the user, the application must immediately exit `ACTIVE`, invalidate the active association, and re-evaluate against the fresh `ConfigurationSnapshot`.
3. **Preconditions**: Application is in `ACTIVE` state for `9FDE37` (`ห้อง ป.2`).
4. **Test Procedure**: (a) Edit `9FDE37` room name to `ห้อง ป.3`; (b) Delete `9FDE37` registration while `9FDE37` remains connected.
5. **Expected Result**: In (a), exits `ACTIVE` $\rightarrow$ `RESOLVING` $\rightarrow$ `ACTIVE` displaying `ห้อง ป.3`. In (b), immediately exits `ACTIVE` $\rightarrow$ `RESOLVING` $\rightarrow$ `UNKNOWN_DEVICE` (no longer displaying `ACTIVE`).
6. **Explicit Failure Condition**: Continuing to display `ACTIVE` for a deleted or obsolete registration.
7. **Evidence Required**: State machine & registration service integration test log.
8. **Verification Category**: Design Verification & Automated Integration Testing (Gate 3).

### AC-12 — Single-Instance `AbandonedMutexException` Recovery & Startup Ready-Handshake (`L-02`, `NEW-M-05`)
1. **Unique AC ID**: `AC-12`
2. **Requirement**: First instance must recover cleanly from `AbandonedMutexException` (acquiring ownership after a simulated crash), and a second instance launched before the first instance finishes initializing its window listener must wait on `InstanceReady_Event` (up to `3,000 ms`) before signaling `ActivateWindow_Event`.
3. **Preconditions**: Test harness simulating (a) an abandoned mutex from a terminated thread/process, and (b) Instance 2 starting 10 ms after Instance 1 acquires the mutex (before Instance 1 signals `InstanceReady_Event` at 300 ms).
4. **Test Procedure**: Run startup sequence for both scenarios.
5. **Expected Result**: In (a), `AbandonedMutexException` is caught, logged as `ABANDONED_MUTEX_RECOVERED`, and Instance 1 starts normally. In (b), Instance 2 waits for `InstanceReady_Event`, signals `ActivateWindow_Event`, Instance 1 receives the activation signal and focuses its Main Window, and Instance 2 exits cleanly without starting a second coordinator.
6. **Explicit Failure Condition**: Unhandled `AbandonedMutexException`, lost activation signal, or two active coordinators.
7. **Evidence Required**: Lifecycle integration test output.
8. **Verification Category**: Design Verification & Automated Integration Testing (Gate 3).

### AC-13 — Read-Only `LegacyDefaultPrinterMode` Handling Including Missing Registry Value (`H-03`, `NEW-M-05`)
1. **Unique AC ID**: `AC-13`
2. **Requirement**: `IWindowsPrinterPolicyInspector` must inspect `LegacyDefaultPrinterMode` read-only (zero Registry writes) and distinguish `1` (`USER_MANAGED_DEFAULT`), `0` (`WINDOWS_MANAGED_DEFAULT_ENABLED` $\rightarrow$ warning), and missing/`null` (`MISSING REGISTRY VALUE — REQUIRES WINDOWS VERSION VALIDATION` $\rightarrow$ caution warning).
3. **Preconditions**: Mock `IWindowsPrinterPolicyInspector` returning `1`, `0`, `null`, and `AccessDenied`.
4. **Test Procedure**: Evaluate policy state for all 4 inputs and verify Registry write call count.
5. **Expected Result**: Exact classification and warning emitted for `0` and `null`; zero Registry write calls in all cases.
6. **Explicit Failure Condition**: Treating `null` silently as `1` (no warning), or writing to the Registry.
7. **Evidence Required**: Unit test output.
8. **Verification Category**: Design Verification & Automated Unit Testing (Gate 3).

### AC-14 — External Default Printer Drift Detection While `ACTIVE` (`NEW-M-05`, `NEW-M-08`)
1. **Unique AC ID**: `AC-14`
2. **Requirement**: If another process or Windows changes the Default Printer while the application is in `ACTIVE` state, `ActiveStateDriftMonitor` (via `WM_SETTINGCHANGE` or the 15-second periodic `GetDefaultPrinterW` check) must detect the drift, exit `ACTIVE` to `SWITCH_FAILED` (`EXTERNAL_DEFAULT_PRINTER_DRIFT`), and notify the user.
3. **Preconditions**: Application in `ACTIVE` state with Default Printer = `"Canon ห้องป.2"`.
4. **Test Procedure**: Change mock `GetDefaultPrinterW` return value to `"Microsoft Print to PDF"` and trigger (a) `WM_SETTINGCHANGE`, or (b) the 15-second periodic timer without `WM_SETTINGCHANGE`.
5. **Expected Result**: In both (a) and (b), application detects `"Microsoft Print to PDF" != "Canon ห้องป.2"`, transitions out of `ACTIVE` to `SWITCH_FAILED` (`EXTERNAL_DEFAULT_PRINTER_DRIFT`), and alerts the user.
6. **Explicit Failure Condition**: Remaining in `ACTIVE` state when `GetDefaultPrinterW` no longer matches the active room's queue.
7. **Evidence Required**: Drift monitor integration test output.
8. **Verification Category**: Design Verification & Automated Integration Testing (Gate 3).

### AC-15 — Backup Restore Validation & Corrupt Backup Rejection (`L-01`, `NEW-M-06`)
1. **Unique AC ID**: `AC-15`
2. **Requirement**: Restoring from `printers.json.bak` must validate JSON syntax, schema version, required fields, and uniqueness of serials, room names, and owned queues; invalid backups must be rejected and quarantined without overwriting current configuration.
3. **Preconditions**: Current configuration has valid registrations; test fixtures provide (a) truncated/corrupt JSON `.bak`, (b) `.bak` with duplicate `usbSerial`, (c) `.bak` with duplicate `ownedQueueName`, and (d) valid `.bak`.
4. **Test Procedure**: Invoke `RestoreFromBackupAsync()` on each fixture.
5. **Expected Result**: Fixtures (a), (b), and (c) are rejected, quarantined to `printers.bak.corrupted.<ts>.json`, and current configuration remains intact; Fixture (d) restores cleanly, increments `ConfigGeneration`, and triggers a fresh scan.
6. **Explicit Failure Condition**: Overwriting valid configuration with any invalid backup from (a), (b), or (c).
7. **Evidence Required**: Filesystem integration test results.
8. **Verification Category**: Design Verification & Automated Integration Testing (Gate 3).

### AC-16 — Queue Rename, Deletion/Recreation & Dynamic Port Reassignment (`M-05`, `NEW-M-08`)
1. **Unique AC ID**: `AC-16`
2. **Requirement**: (a) When a registered printer moves to a new `USB00x` port (`USB001` $\rightarrow$ `USB009`) but keeps its `OwnedQueueName`, resolution succeeds dynamically; (b) when its queue is renamed or deleted/recreated with a new name (`"Canon ห้องป.2"` $\rightarrow$ `"P2_New"`), the app fails closed to `IDENTITY_UNRESOLVED` (`REGISTERED_QUEUE_NAME_DRIFT`) until the user explicitly confirms rebinding `OwnedQueueName`.
3. **Preconditions**: `9FDE37` registered (`OwnedQueueName = "Canon ห้องป.2"`, `LastVerifiedPort = "USB001"`).
4. **Test Procedure**: Simulate connection on `USB009` with queue `"Canon ห้องป.2"` (Case a), then simulate connection where `SWD\PRINTENUM` + Spooler report queue `"P2_New"` on `USB001` (Case b), followed by user confirmation of the rebinding.
5. **Expected Result**: Case (a) switches to `"Canon ห้องป.2"` and updates `LastVerifiedPort = "USB009"`. Case (b) blocks initial auto-switch (`0` `SetDefaultPrinterW` calls, `REGISTERED_QUEUE_NAME_DRIFT`), and switches only after user confirms updating `OwnedQueueName` to `"P2_New"`.
6. **Explicit Failure Condition**: Trusting stale `USB001` in Case (a), or silently switching to an unconfirmed queue name in Case (b).
7. **Evidence Required**: Automated integration test log.
8. **Verification Category**: Design Verification & Automated Integration Testing (Gate 3).

### AC-17 — Dynamic Two-Call `GetDefaultPrinterW` Buffer Sizing & Read-Back Verification (`AC-05`, `Section 6`)
1. **Unique AC ID**: `AC-17`
2. **Requirement**: `GetDefaultPrinterW` must use the two-call dynamic buffer sizing pattern (`pcchBuffer = 0` $\rightarrow$ `ERROR_INSUFFICIENT_BUFFER` $\rightarrow$ allocate `pcchBuffer` chars), handle `ERROR_FILE_NOT_FOUND` (`2`) when no default printer exists, and verify post-switch read-back.
3. **Preconditions**: Mock `IPrintSpoolerGateway` testing a 220-character queue name, `ERROR_FILE_NOT_FOUND` (`2`) pre-switch, and post-switch read-back mismatch.
4. **Test Procedure**: Execute `GetDefaultPrinterW` and `DefaultPrinterSwitchingService` against all 3 cases.
5. **Expected Result**: 220-character queue name is read without truncation; pre-switch `ERROR_FILE_NOT_FOUND` is handled cleanly as `DefaultPrinterBefore = null`; post-switch read-back mismatch transitions to `SWITCH_FAILED`.
6. **Explicit Failure Condition**: Buffer overflow/truncation, crash on `ERROR_FILE_NOT_FOUND`, or false `ACTIVE` state on read-back mismatch.
7. **Evidence Required**: Unit test execution log.
8. **Verification Category**: Design Verification & Automated Unit Testing (Gate 3).

### AC-18 — Bounded Log Retention & Active Log File Safety (`NEW-L-02`)
1. **Unique AC ID**: `AC-18`
2. **Requirement**: Log retention cleanup (30 days / 50 MB cap) must delete oldest closed log files while never deleting, truncating, or corrupting the currently open active log file, and must handle locked historical log files without crashing.
3. **Preconditions**: Temp log directory containing 35 daily log files totaling 60 MB, with today's `app-<yyyyMMdd>.log` actively open for writing and one historical file locked by another stream.
4. **Test Procedure**: Run log retention cleanup while concurrently writing log entries to today's active log file.
5. **Expected Result**: Unlocked closed logs older than 30 days / exceeding 50 MB are deleted; the locked historical file logs a non-fatal `LOG_RETENTION_CLEANUP_WARNING`; today's active log file remains intact with all concurrent entries preserved.
6. **Explicit Failure Condition**: Deletion or corruption of the active log file, or unhandled `IOException` on the locked historical file.
7. **Evidence Required**: Filesystem integration test report.
8. **Verification Category**: Design Verification & Automated Integration Testing (Gate 3).

### AC-19 — Verified vs. Unverified Offline Pre-Registration Gate (`M-01`, `Section 6`)
1. **Unique AC ID**: `AC-19`
2. **Requirement**: Pre-registering an `OFFLINE` historical PnP serial without live physical connection marks `VerificationStatus = UNVERIFIED_OFFLINE`, which must never trigger automatic switching until the printer is connected live and confirmed by the user (`VERIFIED`).
3. **Preconditions**: Offline historical serial `25473A` pre-registered to `"ห้อง ป.3"` (`VerificationStatus = UNVERIFIED_OFFLINE`).
4. **Test Procedure**: (a) Save offline pre-registration; (b) simulate connecting `25473A` via USB; (c) user confirms `"ห้อง ป.3"` binding in prompt.
5. **Expected Result**: In (a) and (b), `SetDefaultPrinterW` call count = `0` and state in (b) enters `UNKNOWN_DEVICE` (awaiting confirmation). In (c), `VerificationStatus` becomes `VERIFIED`, triggers fresh `RESOLVING`, and switches to `"Canon G2010 series (Copy 1)"`.
6. **Explicit Failure Condition**: Auto-switching in (b) while `VerificationStatus == UNVERIFIED_OFFLINE`.
7. **Evidence Required**: Registration & switching integration test output.
8. **Verification Category**: Design Verification & Automated Integration Testing (Gate 3).

### AC-20 — Live Physical Hardware Acceptance (`Test Group C` — Gate 4 Only, `[NOT YET TESTED]`)
1. **Unique AC ID**: `AC-20` (Supersedes v1.1 `AC-14`)
2. **Requirement**: With explicit user authorization at Gate 4, physically connect each available Canon PIXMA G2010 printer individually across at least two different USB host ports, plus a simultaneous two-printer connection test.
3. **Preconditions**: Gate 1, Gate 2, and Gate 3 approved; user explicitly authorizes Gate 4 live physical testing.
4. **Test Procedure**: Connect each printer, verify serial detection, queue resolution, room registration confirmation, Default Printer switching (`Get-CimInstance Win32_Printer`), safe disconnect, and dual-printer `MULTIPLE_DEVICES_BLOCKED` behavior.
5. **Expected Result**: 100% accurate physical printer identification and Default Printer switching across USB ports; `0` switch calls when 2 physical printers are connected simultaneously.
6. **Explicit Failure Condition**: Any wrong-queue switch, failure to block on 2 connected printers, or unverified status claim.
7. **Evidence Required**: User-witnessed Gate 4 Hardware Testing Report with actual PnP and Spooler transcripts.
8. **Verification Category**: **Requires Later Physical Hardware Testing (Gate 4 — NOT YET TESTED)**.

---

## 19. Adversarial Test Matrix (18 Mandatory Challenge Scenarios)

| Scenario # | Adversarial Challenge Scenario | Governing Section & Rule | Verifying AC ID | Expected Fail-Safe Outcome |
|---:|---|---|---|---|
| **1** | 1 valid Canon G2010 + 1 synthesized-ID (`&`) Canon G2010 connected simultaneously | Sec 4.1 Stage A, Sec 11.1 (`NEW-H-01`) | `AC-02` | Stage A counts `2` physical roots $\rightarrow$ `MULTIPLE_DEVICES_BLOCKED` (`0` switch calls). |
| **2** | 2 physical printers connected, each with `MI_00` and `MI_01` child nodes (6 total USB nodes) | Sec 4.1 Stage A, Sec 11.1 (`NEW-H-01`) | `AC-02`, `AC-03` | Stage A excludes `MI_00`/`MI_01` and counts `2` physical roots $\rightarrow$ `MULTIPLE_DEVICES_BLOCKED` (`0` switch calls). |
| **3** | PnP tree changes / device removed during 4-layer `CfgMgr32` traversal (`CR_NO_SUCH_DEVNODE`) | Sec 4.2 (`NEW-H-02`) | `AC-05` | Logs `CONFIGRET 0x0000000D (13)`, aborts walk cleanly, transitions to `IDLE` (`0` switch calls). |
| **4** | Dynamic `USB00x` port reassigned (`USB001` $\rightarrow$ `USB009`) for a registered printer | Sec 5.2 Rule 1 (`NEW-M-08`) | `AC-16` | Live PnP walk resolves `USB009` $\rightarrow$ matches `OwnedQueueName` $\rightarrow$ switches and updates `LastVerifiedPort`. |
| **5** | Queue name owned by `Serial A` is resolved by `Serial B` due to port recycling | Sec 4.3 Step 8, Sec 5.2 Rule 2 (`NEW-H-03`) | `AC-06` | Fails closed to `IDENTITY_UNRESOLVED` (`QUEUE_COLLISION_WITH_REGISTERED_ROOM`), `0` switch calls. |
| **6** | Resolved queue remains `WorkOffline == True` after all 6 retry attempts (`3,000 ms`) | Sec 4.3 Step 9, Sec 7.2 (`NEW-M-01`) | `AC-07` | Fails closed to `SWITCH_FAILED` (`QUEUE_WORK_OFFLINE`), `0` `SetDefaultPrinterW` calls. |
| **7** | Printer disconnects immediately after final pre-switch presence check passes | Sec 8.2 (`NEW-M-02`) | `AC-08` | Removal event (`Gen N+1`) immediately transitions state to `IDLE`; no arbitrary fallback printer selected. |
| **8** | User submits print job while application is in `RESOLVING` or `SWITCHING` | Sec 7.1, Sec 9.4 (`NEW-M-03`) | `AC-09` | UI/Tray clearly displays `Resolving Printer` / `Switching Printer` (non-ACTIVE) and instructs user to wait for `Active`. |
| **9** | Registration is edited, deleted, or restored while background scan is in `RESOLVING` | Sec 6.2, Sec 8.1 (`NEW-M-04`) | `AC-10` | `ConfigGeneration` increments, stale scan is canceled (`0` switches), fresh scan runs on new immutable snapshot. |
| **10** | Currently `ACTIVE` printer's registration is edited or deleted | Sec 6.2, Sec 7.2 (`NEW-M-07`) | `AC-11` | Immediately exits `ACTIVE`, invalidates old association, and re-evaluates against new snapshot. |
| **11** | Backup restore (`printers.json.bak`) attempts to introduce duplicate serials or duplicate owned queues | Sec 13.3 (`NEW-M-06`) | `AC-15` | Restore rejected, corrupt backup quarantined to `printers.bak.corrupted.<ts>.json`, active config untouched. |
| **12** | Backup file `printers.json.bak` is truncated or malformed JSON | Sec 13.3 (`NEW-M-06`) | `AC-15` | Restore rejected at JSON parse step, active config untouched, user alerted. |
| **13** | First application instance crashes while holding `SingleInstance_Mutex` | Sec 16.1 (`NEW-M-05`) | `AC-12` | Next launch catches `AbandonedMutexException`, acquires ownership, logs recovery, and runs normally. |
| **14** | Second instance starts 10 ms after first instance before window listener is ready | Sec 16.1 (`NEW-M-05`) | `AC-12` | Second instance waits on `InstanceReady_Event` (up to `3,000 ms`), then signals `ActivateWindow_Event` and exits. |
| **15** | `LegacyDefaultPrinterMode` registry value is missing (`null`) | Sec 10.1 (`NEW-M-05`) | `AC-13` | Classified as `MISSING REGISTRY VALUE — REQUIRES WINDOWS VERSION VALIDATION`, caution warning shown, `0` Registry writes. |
| **16** | Another process changes the Windows Default Printer while application is `ACTIVE` | Sec 7.2, Sec 10.2 (`NEW-M-05`, `NEW-M-08`) | `AC-14` | `ActiveStateDriftMonitor` detects drift via `WM_SETTINGCHANGE` / 15s poll, exits `ACTIVE` to `SWITCH_FAILED` (`EXTERNAL_DEFAULT_PRINTER_DRIFT`). |
| **17** | Printer queue is deleted and recreated (or renamed) in Windows Print Spooler | Sec 5.2 Rule 3, Sec 12.1 (`NEW-M-08`) | `AC-16` | Fails closed to `IDENTITY_UNRESOLVED` (`REGISTERED_QUEUE_NAME_DRIFT`) or `SWITCH_FAILED` (`1801`/`1905`) until user confirms new queue binding. |
| **18** | Log retention cleanup runs while the application is actively writing to today's log file | Sec 14.2 (`NEW-L-02`) | `AC-18` | Active log file is excluded from cleanup and remains uncorrupted; locked old files log non-fatal warning. |

---

## 20. Risk Register

| Risk ID | Risk Description | Evidence Classification | Version 1.2 Mitigation |
|---|---|---|---|
| **R-01** | Synthesized `&`-serial G2010 plugged in alongside a valid G2010 bypasses multi-device check. | `[DESIGN REQUIREMENT]` | Stage A counts all `^USB\\VID_04A9&PID_183A\\[^\\]+$` root nodes before Stage B serial validation (`NEW-H-01`, `AC-02`). |
| **R-02** | Windows recycles `USB001` onto another printer while an old room's queue still references `USB001`. | `[ASSUMPTION — REQUIRES VALIDATION]` | Cross-registration `OwnedQueueName` collision check fails closed with `QUEUE_COLLISION_WITH_REGISTERED_ROOM` (`NEW-H-03`, `AC-06`). |
| **R-03** | Teacher pre-registers an offline generic queue (`Copy 1`) to the wrong classroom. | `[VERIFIED]` (5 generic queues in Phase 0) | Offline pre-registrations are marked `UNVERIFIED_OFFLINE` and blocked from auto-switching until confirmed during a live connection (`Section 6.1`, `AC-19`). |
| **R-04** | Queue remains `WorkOffline == True` after plug-in because `"Use Printer Offline"` was checked in Windows. | `[DESIGN REQUIREMENT]` | Fail closed after 6 retries (`0` `SetDefaultPrinterW` calls, `QUEUE_WORK_OFFLINE`) (`NEW-M-01`, `AC-07`). |
| **R-05** | Teacher clicks Print during the 1–3 s USB resolution window before switching completes. | `[DESIGN REQUIREMENT]` | Explicit `Resolving Printer` / `Switching Printer` status and user guidance to wait for `Active` (`NEW-M-03`, `AC-09`). |
| **R-06** | Windows or another app overrides the Default Printer while the printer remains connected. | `[VERIFIED]` (`LegacyDefaultPrinterMode` mechanism) | Read-only policy check (`0`, `1`, `MISSING`) + `ActiveStateDriftMonitor` (`WM_SETTINGCHANGE` + 15s `GetDefaultPrinterW` poll) (`NEW-M-05`, `AC-13`, `AC-14`). |

---

## 21. Consolidated Findings Traceability Matrix (`H-01`–`L-02` & `NEW-H-01`–`NEW-L-02`)

Every finding from both the Phase 1 Independent Plan Review (`v1.0` $\rightarrow$ `v1.1`) and the Independent Adversarial Architecture Audit (`P1-AUD-04`, `v1.1` $\rightarrow$ `v1.2`) has an explicit, verifiable disposition in Version 1.2:

| Finding ID(s) | Severity | Finding Title | Version 1.2 Section(s) | Governing Requirement / Rule | Verifying AC ID(s) | Verification Evidence |
|---|---|---|---|---|---|---|
| **`H-01`** | **HIGH** | `.NET 10 SDK` Prerequisite & Gate 2 Lock | Sec 2.1, Sec 17 (`WP-01`), Sec 22 | `.NET 10.0.10` Runtime $\ne$ SDK; SDK install locked until Gate 2 approval. | `AC-01` | Gate 2 lock in Sec 22; build test in `AC-01`. |
| **`H-02`** *(consolidated with **`NEW-M-02`**)* | **HIGH / MEDIUM** | Multi-Layer USB PnP Enumeration Asynchrony & Non-Atomic Pre-Switch Presence Check | Sec 8.1, Sec 8.2, Sec 17 (`WP-02`, `WP-05`) | `800 ms` debounce (`2,500 ms` cap), `6 x 500 ms` retries, `DetectionGeneration` cancellation, non-transactional pre-switch check + immediate post-switch disconnect transition to `IDLE`. | `AC-05`, `AC-08`, `AC-09` | Concurrency & disconnect race specifications in Sec 8.1–8.2 and `AC-08`. |
| **`H-03`** *(consolidated with **`NEW-M-05`**)* | **HIGH / MEDIUM** | Read-Only `LegacyDefaultPrinterMode` Policy Check (`1`, `0`, `MISSING`) | Sec 2.1, Sec 10.1, Sec 17 (`WP-05`) | Read-only inspection classifying `1`, `0`, and `MISSING REGISTRY VALUE — REQUIRES WINDOWS VERSION VALIDATION`; zero Registry writes. | `AC-13` | Policy table in Sec 10.1 and `AC-13`. |
| **`M-01`** *(consolidated with **Sec 6 Offline Registration**)* | **MEDIUM** | Live vs. Historical (`OFFLINE`) PnP Registration & `VERIFIED` vs. `UNVERIFIED_OFFLINE` Gate | Sec 6.1, Sec 6.2, Sec 17 (`WP-04`) | Historical PnP devices badged `OFFLINE`; offline pre-registrations marked `UNVERIFIED_OFFLINE` and blocked from auto-switching until confirmed live. | `AC-04`, `AC-19` | Verification status matrix in Sec 6.1 and `AC-19`. |
| **`M-02`** *(consolidated with **`NEW-H-02`**)* | **HIGH / MEDIUM** | Complete `CfgMgr32.dll` Top-Down/Phantom Enumeration & `CONFIGRET` Error Logging | Sec 3, Sec 4.2, Sec 14.1, Sec 17 (`WP-03`) | Uses `CM_Get_Device_ID_List_SizeW`, `CM_Get_Device_ID_ListW` (`PRESENT` vs. all), `CM_Locate_DevNodeW` (`NORMAL` vs. `PHANTOM`), `CM_Get_Device_IDW`, and logs `CONFIGRET` in hex/dec (never `GetLastWin32Error()`). | `AC-04`, `AC-05` | Full API & `CONFIGRET` specification in Sec 4.2 and `AC-04`/`AC-05`. |
| **`M-03`** | **MEDIUM** | Safe Non-Blocking `WM_SETTINGCHANGE` Broadcast | Sec 9.3 Step 6, Sec 17 (`WP-05`) | `SendMessageTimeoutW` (`500 ms` timeout, `SMTO_ABORTIFHUNG`); timeout is non-fatal after `GetDefaultPrinterW` read-back succeeds. | `AC-17` | Broadcast specification in Sec 9.3 Step 6. |
| **`M-04`** *(consolidated with **`NEW-M-04`**, **`NEW-M-07`**)* | **MEDIUM** | Explicit 11-State Machine, Concurrent Registration Mutation & `ACTIVE` Invalidation | Sec 6.2, Sec 7.1, Sec 7.2, Sec 8.1 | Immutable `ConfigurationSnapshot` with `ConfigGeneration`; mutating/deleting any registration (including currently `ACTIVE`) cancels stale scans, exits `ACTIVE`, and forces fresh scan. | `AC-10`, `AC-11` | Transition matrix in Sec 7.2 and `AC-10`/`AC-11`. |
| **`M-05`** *(consolidated with **`NEW-M-01`**, **Sec 6 Spooler Errors**)* | **MEDIUM** | Exact Single-Port Match, Fail-Closed `WorkOffline` (`0` Switch Calls), and Per-Operation Spooler Error Classification | Sec 4.3 Steps 7 & 9, Sec 12.1, Sec 17 (`WP-03`, `WP-07`) | Rejects pooled ports; persistent `WorkOffline == True` fails closed to `SWITCH_FAILED` (`QUEUE_WORK_OFFLINE`) with `0` `SetDefaultPrinterW` calls; per-operation Win32 error table (`122`, `1722`, `1726`, `1727`, `2`, `1801`, `1905`, `5`). | `AC-07`, `AC-16`, `AC-17` | Step 9 fail-closed rule, Sec 12.1 table, and `AC-07`. |
| **`L-01`** *(consolidated with **`NEW-M-06`**)* | **MEDIUM / LOW** | Atomic Config Persistence, Corrupt Quarantine & 7-Step Backup Restore Validation | Sec 13.1, Sec 13.2, Sec 13.3, Sec 17 (`WP-09`) | `.tmp` flush + read-back, `.bak` copy, `printers.corrupted.<ts>.json` quarantine, and 7-step validation of `printers.json.bak` before restore (quarantining invalid backups to `printers.bak.corrupted.<ts>.json`). | `AC-15` | Sec 13.2–13.3 and `AC-15`. |
| **`L-02`** *(consolidated with **`NEW-M-05`**)* | **MEDIUM / LOW** | Single-Instance Mutex, `AbandonedMutexException` Recovery & `InstanceReady_Event` Handshake | Sec 16.1, Sec 17 (`WP-10`) | Catches `AbandonedMutexException` as acquired ownership; Instance 2 waits on `InstanceReady_Event` (`3,000 ms`) before signaling `ActivateWindow_Event`. | `AC-12` | Sec 16.1 and `AC-12`. |
| **`NEW-H-01`** | **HIGH** | Two-Stage Physical Root Counting vs. Serial Format Validation | Sec 4.1, Sec 11.1, Sec 17 (`WP-03`, `WP-06`) | Stage A counts all present `^USB\\VID_04A9&PID_183A\\[^\\]+$` root nodes (including `&`-synthesized IDs, excluding `&MI_` children) before Stage B serial validation. | `AC-02`, `AC-03` | Sec 4.1 Stage A/B and `AC-02`/`AC-03`. |
| **`NEW-H-03`** *(consolidated with **`NEW-M-08`**)* | **HIGH / MEDIUM** | Cross-Registration Queue Ownership Collision (`QUEUE_COLLISION_WITH_REGISTERED_ROOM`) & Queue Drift | Sec 4.3 Step 8, Sec 5.1, Sec 5.2, Sec 13.1 | Distinguishes `OwnedQueueName` from `LastVerifiedQueueName`; fails closed if resolved queue is owned by another serial or renamed without user confirmation. | `AC-06`, `AC-16` | Sec 4.3 Step 8, Sec 5.1–5.2, and `AC-06`/`AC-16`. |
| **`NEW-M-03`** | **MEDIUM** | Print Job Routing Boundary & Transient UI States | Sec 7.1, Sec 9.4, Sec 15, Sec 17 (`WP-08`) | Displays `Resolving Printer` and `Switching Printer` before `Active`; documents that `SetDefaultPrinterW` does not reroute already-submitted jobs or open print dialogs. | `AC-09` | Sec 9.4 and `AC-09`. |
| **`NEW-M-05` (Drift)** *(consolidated with **`NEW-M-08`**)* | **MEDIUM** | External Default Printer Drift Detection While `ACTIVE` | Sec 3, Sec 7.2, Sec 10.2 | `ActiveStateDriftMonitor` listens for `WM_SETTINGCHANGE` and polls `GetDefaultPrinterW` every 15s while `ACTIVE`, exiting `ACTIVE` to `SWITCH_FAILED` (`EXTERNAL_DEFAULT_PRINTER_DRIFT`) on external change. | `AC-14` | Sec 10.2 and `AC-14`. |
| **Sec 6 (`GetDefaultPrinterW`)** | **MEDIUM** | Dynamic Two-Call `GetDefaultPrinterW` Buffer Sizing | Sec 9.2, Sec 12.1 | Queries required `pcchBuffer` length first (`ERROR_INSUFFICIENT_BUFFER`), allocates dynamic buffer, and handles `ERROR_FILE_NOT_FOUND` (`2`). | `AC-17` | Sec 9.2 and `AC-17`. |
| **`NEW-L-01`** | **LOW** | Historical Verification Report Integrity & V1.2 Hash/Line Metadata | Header, Sec 2.2 | Preserves v1.1 Verification Report untouched; records exact v1.2 hashes, sizes, line counts, and timestamps in `SCHOOL-PRINTER-AUTO-SWITCH-PHASE-1-V1.2-VERIFICATION-REPORT.md`. | Verified in V1.2 Report | V1.2 Verification Report Sections 3–8. |
| **`NEW-L-02`** | **LOW** | Bounded Log Retention (30 Days / 50 MB) & Active Log Protection | Sec 14.2, Sec 17 (`WP-09`) | Retains max 30 days / 50 MB of closed logs; excludes active open log file; catches locked-file `IOException` non-fatally. | `AC-18` | Sec 14.2 and `AC-18`. |

---

## 22. Authorization Gates and Explicit Gate Control

### 22.1 Sequential Release Gates (`[DESIGN REQUIREMENT]`)

1. **Gate 1 — Architecture & Version 1.2 Plan Approval**: User reviews this Version 1.2 Implementation Plan and its accompanying Version 1.2 Independent Verification Report, and explicitly approves the architecture.
2. **Gate 2 — Development & `.NET 10 SDK` Installation Authorization**: User explicitly authorizes installing `.NET 10 SDK` and creating C# solution, project, and source files.
3. **Gate 3 — Automated Test Approval**: User reviews hardware-free Unit (`Test Group A`) and Integration (`Test Group B`) test execution results covering `AC-01` through `AC-19`.
4. **Gate 4 — Physical Hardware Test Approval**: User explicitly authorizes and participates in live physical Canon PIXMA G2010 connection and Default Printer switching tests (`Test Group C` / `AC-20`).
5. **Gate 5 — Release Approval**: User approves packaging, Thai user manual, and final executable distribution.

### 22.2 Explicit Current Gate Status

- **Gate 1 — Architecture Approval: `PENDING USER DECISION`**
- **Gate 2 — Development Authorization: `NOT AUTHORIZED`**
- **Source Code & Project File Creation: `NOT AUTHORIZED`**
- **`.NET 10 SDK` & Package Installation: `NOT AUTHORIZED`**
- **Windows Registry / Printer / Spooler Configuration Changes: `NOT AUTHORIZED`**
- **Gate 4 — Physical Printer Testing: `NOT AUTHORIZED`**
- **Gate 5 — Production Deployment: `NOT AUTHORIZED`**

