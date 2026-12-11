# SCHOOL PRINTER AUTO SWITCH — PHASE 1 INDEPENDENT PLAN REVIEW

- **Project**: School Printer Auto Switch
- **Project Directory**: `D:\SchoolPrinterAutoSwitch`
- **Deliverable**: `D:\SchoolPrinterAutoSwitch\SCHOOL-PRINTER-AUTO-SWITCH-PHASE-1-INDEPENDENT-PLAN-REVIEW.md`
- **Review Timestamp**: 2026-11-19T16:06:00+07:00
- **Reviewed Artifact**: Phase 1 Implementation Plan & Acceptance Criteria (v1.0)
- **Baseline Evidence**: [SCHOOL-PRINTER-AUTO-SWITCH-HARDWARE-AUDIT-REPORT.md](file:///D:/SchoolPrinterAutoSwitch/SCHOOL-PRINTER-AUTO-SWITCH-HARDWARE-AUDIT-REPORT.md)
- **Approved Stack**: C# / .NET 10 LTS (`net10.0-windows`) / WPF / System Tray
- **Review Verdict**: **`APPROVED WITH CONDITIONS`**

---

## Executive Summary

An independent, read-only technical review of the **Phase 1 Implementation Plan & Acceptance Criteria (v1.0)** was conducted against the real hardware, PnP, Print Spooler, and toolchain evidence gathered during Phase 0 on the target Windows 11 machine (Build `26320`).

The Phase 1 plan is **architecturally sound, safety-first, and directly aligned with the actual 4-layer Windows PnP hierarchy** observed on the 6 physical Canon PIXMA G2010 printers (`VID_04A9&PID_183A`). Its state machine, multi-device blocking policy, disconnect safety, and refusal to rely on model names or static port numbers directly address the core failure modes of multi-printer USB switching on Windows.

No `CRITICAL` architectural blockers were found. However, **3 `HIGH` findings**, **5 `MEDIUM` findings**, and **2 `LOW` findings** were identified that must be incorporated as explicit engineering conditions when **Gate 2 (Development Approval)** is authorized.

---

## 1. Work Package Technical Feasibility Review (`WP-01` – `WP-10`)

| Work Package | Feasibility | Technical Assessment against Phase 0 Evidence |
|---|---|---|
| **WP-01 — Project Foundation** | **FEASIBLE (Condition: SDK Install at Gate 2)** | The host already has `Microsoft.NETCore.App 10.0.10` and `Microsoft.WindowsDesktop.App 10.0.10` runtimes installed. However, no `.NET 10 SDK` is currently installed (`C:\Program Files\dotnet\sdk` is absent). Gate 2 authorization must include installing the `.NET 10 SDK` so `dotnet build` and `dotnet test` can execute. Clean separation via interfaces (`IPnpDeviceEnumerator`, `IPrintSpoolerGateway`, `IDefaultPrinterSwitcher`, `IRoomRegistryStore`) enables 100% hardware-free unit testing and Dry Run mode. |
| **WP-02 — USB Device Detection** | **FEASIBLE** | `RegisterDeviceNotificationW` (`WM_DEVICECHANGE`) hooked to a hidden/main WPF `HwndSource` reliably receives `DBT_DEVICEARRIVAL`, `DBT_DEVICEREMOVECOMPLETE`, and `DBT_DEVNODES_CHANGED`. Must be paired with a re-entrant debounce timer and staged PnP readiness polling (see Finding H-02). |
| **WP-03 — Physical Device Identity Resolution** | **FEASIBLE (Proven in Phase 0)** | All 6 inspected Canon PIXMA G2010 printers expose factory USB serials (`9FDE37`, `25473A`, `2526DD`, `B5F219`, `252D1C`, `B0098A`) at `USB\VID_04A9&PID_183A\<SERIAL>`, and every unit maps deterministically through `MI_01` $\rightarrow$ `USBPRINT\...&USB00x` $\rightarrow$ `SWD\PRINTENUM\{GUID}` with a shared `DEVPKEY_Device_ContainerId`. |
| **WP-04 — Room Registration UI** | **FEASIBLE** | Interactive WPF registration view supporting 10+ devices, uniqueness validation (`1 Serial <-> 1 Room`), explicit overwrite confirmation, and live PnP verification. Should also allow pre-labeling known historical PnP serials clearly badged as `Offline (PnP Historical)` while verifying live mapping upon connection (see Finding M-01). |
| **WP-05 — Automatic Default Printer Switching** | **FEASIBLE** | Win32 `SetDefaultPrinterW` + `GetDefaultPrinterW` (`winspool.drv`) works without Administrator privileges. Verified on this host that `HKCU\...\Windows\LegacyDefaultPrinterMode = 1` (`"Let Windows manage my default printer"` is currently OFF). App must still monitor `LegacyDefaultPrinterMode` to warn if Windows overrides the default printer on other machines (see Finding H-03). |
| **WP-06 — Multiple Device Safety** | **FEASIBLE** | Counting all `Present == True` root composite nodes matching `USB\VID_04A9&PID_183A\*` (and cross-checking active `USBPRINT\CANONG2010_SERIES\*` nodes) deterministically detects $>1$ connected Canon G2010 units and transitions to `MULTIPLE_DEVICES_BLOCKED`. |
| **WP-07 — Disconnect and Error Handling** | **FEASIBLE** | Passing a `CancellationToken` tied to the current device generation ID cancels any in-flight stabilization/resolution task immediately when `DBT_DEVICEREMOVECOMPLETE` fires or when the device disappears during re-enumeration. |
| **WP-08 — System Tray and UX** | **FEASIBLE** | Enabling `<UseWindowsForms>true</UseWindowsForms>` alongside `<UseWPF>true</UseWPF>` in the `.NET 10` project gives native access to `System.Windows.Forms.NotifyIcon` inside the installed `Microsoft.WindowsDesktop.App 10.0.10` runtime with **zero third-party NuGet dependencies**. |
| **WP-09 — Configuration and Logging** | **FEASIBLE** | `%AppData%\SchoolPrinterAutoSwitch\printers.json` with write-through temp file, JSON validation, `.bak` rotation, and corrupt-file quarantine (`printers.corrupted.<timestamp>.json`) prevents data loss. Structured JSONL / rolling text logs in `%AppData%\SchoolPrinterAutoSwitch\logs\`. |
| **WP-10 — Startup and Lifecycle** | **FEASIBLE** | Per-user `HKCU\Software\Microsoft\Windows\CurrentVersion\Run` optional toggle (no Admin required), named single-instance Mutex (`Local\SchoolPrinterAutoSwitch_SingleInstance`), and clean `HwndSource` / `NotifyIcon` teardown on logout/shutdown. |

---

## 2. Review of USB PnP Identity & Printer Queue Mapping Strategy

Cross-checking `WP-03` against Phase 0 hardware evidence confirms that the 8-step resolution strategy is 100% aligned with Windows internals, provided it uses the **Win32 Configuration Manager API (`CfgMgr32.dll`)** rather than slow WMI queries:

1. **Root Device Enumeration**:
   - Filter present PnP device instances starting with `USB\VID_04A9&PID_183A\`.
   - Distinguish the **Root USB Composite Device** (`USB\VID_04A9&PID_183A\<SERIAL>`) from its interface children (`USB\VID_04A9&PID_183A&MI_00\...` and `USB\VID_04A9&PID_183A&MI_01\...`) by verifying that the device ID segment before the second backslash has **no `&MI_`** token.
2. **Serial Number Validation**:
   - Extract `<SERIAL>` (the third path segment of `USB\VID_04A9&PID_183A\<SERIAL>`).
   - **Critical Windows PnP Rule**: If a USB device lacks a hardware serial descriptor, Windows synthesizes an instance ID containing `&` (e.g., `6&13E0CE75&0&3`). The validator MUST reject any serial that is empty, contains `&`, or fails alphanumeric format validation (`^[A-Za-z0-9]{4,32}$`), returning `IDENTITY_UNRESOLVED`.
3. **4-Layer Hierarchy & Dual-Corroboration Queue Resolution**:
   - **Step A (Parent-Child Traversal)**: From `USB\VID_04A9&PID_183A\<SERIAL>`, inspect child nodes via `CM_Get_Child` / `CM_Get_Sibling` (or `DEVPKEY_Device_Children`) to locate the `MI_01` child (`USB\VID_04A9&PID_183A&MI_01\...`), then its `USBPRINT` child (`USBPRINT\CANONG2010_SERIES\...&USB00x`).
   - **Step B (Port Resolution)**: Extract the active virtual USB port (`USB00x`) from:
     1. The `GUID_DEVINTERFACE_USBPRINT` registry key (`HKLM\SYSTEM\CurrentControlSet\Control\DeviceClasses\{28d78fad-5a12-11d1-ae5b-0000f803a8c2}` $\rightarrow$ matching `DeviceInstance == MI_01_InstanceId` $\rightarrow$ `#\Device Parameters` $\rightarrow$ `Base Name` + `Port Number` formatted as `USB00x`), **AND**
     2. Corroborate against the trailing `&USB00x` suffix of the active `USBPRINT` child `InstanceId`.
   - **Step C (ContainerId & Queue Match)**:
     1. Read `DEVPKEY_Device_ContainerId` on the root composite device and verify it matches `DEVPKEY_Device_ContainerId` on the `USBPRINT` node and the `SWD\PRINTENUM\{GUID}` PrintQueue node.
     2. Enumerate Windows Print Spooler queues (`EnumPrintersW` / `PRINTER_INFO_2`), locate queues whose `pPortName` equals the verified `USB00x` port (and whose `FriendlyName` matches the `SWD\PRINTENUM` node), and confirm uniqueness.
     3. If two different Canon G2010 queues in Windows Spooler are bound to the same `USB00x` port, or if the `ContainerId` chain does not match, return `IDENTITY_UNRESOLVED`.

---

## 3. Windows 10 / 11 API Compatibility Risks

1. **Windows 10/11 `"Let Windows manage my default printer"` (`LegacyDefaultPrinterMode`)**:
   - When `HKCU\Software\Microsoft\Windows NT\CurrentVersion\Windows\LegacyDefaultPrinterMode` is `0` (the Windows 10/11 default for fresh profiles), Windows dynamically changes the Default Printer to the last printer used by any app (e.g., `Microsoft Print to PDF`).
   - While Phase 0 confirmed `LegacyDefaultPrinterMode = 1` on this specific computer, the application must check this value in a read-only manner and warn the user if Windows automatic default-printer management is active on a target machine.
2. **`CfgMgr32.dll` vs. WMI `Win32_PnPEntity` Compatibility**:
   - WMI `Win32_PnPEntity` does not expose `DEVPKEY_Device_ContainerId` or `DEVPKEY_Device_Parent` as direct WMI properties on older Windows 10 builds without invoking the WMI `GetDeviceProperties` method, and WMI queries suffer from 400–1200 ms latency and WMI service lock contention.
   - Win32 `CfgMgr32.dll` (`CM_Locate_DevNodeW`, `CM_Get_DevNode_Status`, `CM_Get_Parent`, `CM_Get_Child`, `CM_Get_Sibling`, `CM_Get_DevNode_PropertyW`) is natively supported on **all versions of Windows Vista through Windows 10 and Windows 11**, executes in `< 2 ms`, and requires no elevation.
3. **Print Spooler `PRINTER_INFO_2` Port String Formatting**:
   - In rare configurations, a Windows printer queue's `pPortName` can contain a comma-separated list of ports (pooled printing, e.g., `"USB001,USB003"`). The queue verifier must reject pooled ports for Canon G2010 queues and require an exact single-port match (`string.Equals(portName.Trim(), resolvedUsbPort, StringComparison.OrdinalIgnoreCase)`).

---

## 4. Concurrency, Event Ordering, Device Removal, and Race Conditions

When a Canon PIXMA G2010 is plugged in or unplugged, Windows does **not** emit a single atomic event. Instead, it emits a burst of 4 to 8 `WM_DEVICECHANGE` messages over ~300–1500 ms as each PnP layer (`USB Composite` $\rightarrow$ `MI_00` $\rightarrow$ `MI_01` $\rightarrow$ `USBPRINT` $\rightarrow$ `SWD\PRINTENUM`) enumerates.

### Identified Race Conditions & Required Controls

1. **Race 1 — Premature Resolution Before `USBPRINT` / `PrintQueue` Layer Finishes Enumerating**:
   - *Scenario*: Root `USB\VID_04A9&PID_183A\9FDE37` is `Present = True` at $t = 50\text{ ms}$, but `USBPRINT\...&USB001` only becomes `Present = True` at $t = 900\text{ ms}$.
   - *Control*: Use a **generation-stamped `CancellationTokenSource`** with an initial **800 ms debounce timer** (reset on each new `WM_DEVICECHANGE` message, capped at a max debounce wait of 2500 ms), followed by a **bounded retry loop in `RESOLVING` state** (up to 6 attempts at 500 ms intervals = 3.0 seconds max) waiting for the complete 4-layer PnP chain (`Root` $\rightarrow$ `MI_01` $\rightarrow$ `USBPRINT` $\rightarrow$ `PrintQueue`) to settle.
2. **Race 2 — Rapid Plug / Unplug Bounce (Mid-Resolution Disconnect)**:
   - *Scenario*: User plugs in a printer and immediately unplugs it 400 ms later while `RESOLVING` is running.
   - *Control*: Every hardware event increments an atomic `long _detectionGeneration` counter and cancels the previous `CancellationTokenSource`. Before transitioning to `SWITCHING` or calling `SetDefaultPrinterW`, the worker must re-verify that `_detectionGeneration` has not changed AND that `CM_Get_DevNode_Status` still reports `DN_STARTED` (`Present = True`) for the target serial.
3. **Race 3 — UI Thread Blocking & Re-Entrancy**:
   - *Scenario*: Running PnP queries or `SetDefaultPrinterW` directly inside the WPF `WndProc` handler freezes the UI and causes re-entrant `WM_DEVICECHANGE` processing.
   - *Control*: `WndProc` must only enqueue a lightweight trigger onto a single-reader `System.Threading.Channels.Channel<DeviceChangeSignal>` (or serialized background coordinator). All PnP traversal and Spooler calls run off the UI thread, and state transitions are marshaled cleanly to the WPF UI dispatcher.

---

## 5. Default Printer Switching & Verification Logic Review

The 9-step switching procedure in `WP-05` is strong. To make it airtight against Windows Spooler edge cases:

1. **Idempotency / No-Op Check (Step 4–5)**:
   - When `GetDefaultPrinterW` already returns the exact verified queue name (case-insensitive match) AND the physical device + queue mapping is verified, do **not** call `SetDefaultPrinterW` unnecessarily; transition to `ACTIVE`, log `"Default printer already set to verified queue"`, and show the room active status without redundant OS broadcasts.
2. **Post-Switch Independent Verification (Step 6–7)**:
   - After `SetDefaultPrinterW(targetQueue)` returns `true`, perform a fresh call to `GetDefaultPrinterW` (and optionally wait 100 ms and re-read once) to confirm Windows persisted the change in `HKCU\Software\Microsoft\Windows NT\CurrentVersion\Windows\Device`.
   - Broadcast `WM_SETTINGCHANGE` (`"windows"`) with `SendNotifyMessageW(HWND_BROADCAST, ...)` (using `SendNotifyMessageW` or `SendMessageTimeoutW` with a 500 ms timeout — **never blocking `SendMessageW(HWND_BROADCAST)`**, which can hang indefinitely if any background app on the desktop has a hung message loop!).

---

## 6. Configuration Integrity & Recovery Review

`WP-09` specifies `%AppData%\SchoolPrinterAutoSwitch\printers.json`. To guarantee zero silent data loss:

1. **Strict Schema & Validation Rules**:
   - Require `SchemaVersion` (integer, initially `1`).
   - Enforce unique `UsbSerial` (case-insensitive normalized uppercase hex, e.g., `"9FDE37"`) and unique `RoomName` (trimmed, case-insensitive) across all entries.
2. **Crash-Safe Atomic Write Protocol**:
   - Write to `printers.json.tmp` with `FileStream` flushed to disk (`Flush(flushToDisk: true)`).
   - Deserialize `printers.json.tmp` back into memory to verify integrity before touching `printers.json`.
   - Copy current valid `printers.json` to `printers.json.bak` (`overwrite: true`).
   - Atomically replace `printers.json` using `File.Replace("printers.json.tmp", "printers.json", "printers.json.bak")` (or `File.Move(..., overwrite: true)` when creating for the first time).
3. **Corrupt Configuration Quarantine**:
   - If `printers.json` fails JSON parsing or schema validation on startup:
     - **Never overwrite it with an empty list.**
     - Copy/rename the malformed file to `printers.corrupted.<yyyyMMdd-HHmmss>.json`.
     - Enter a safe configuration warning state in the UI, notify the user, and allow explicit restoration from `printers.json.bak`.

---

## 7. Review of Acceptance Criteria (`AC-01` – `AC-10`) for Objective Testability

Every acceptance criterion in Section 6 was evaluated for objective, binary testability:

| Criterion | Testability Assessment | Required Verification Method |
|---|---|---|
| **AC-01 — Project Integrity** | **TESTABLE** | Verified via `dotnet build -c Release` exit code `0`, automated startup smoke test in Dry Run mode, and architectural dependency test verifying UI project/namespace does not directly invoke Win32 P/Invoke. |
| **AC-02 — Physical Device Identification** | **TESTABLE** | Unit tests feed the 6 real Phase 0 PnP snapshots (`9FDE37`, `25473A`, `2526DD`, `B5F219`, `252D1C`, `B0098A`), plus 4 synthetic serials (total 10), model-only nodes, and malformed `&`-synthetic instance IDs (`USB\VID_04A9&PID_183A\6&12345&0&1`). |
| **AC-03 — Queue Mapping** | **TESTABLE** | Unit & integration tests verify 4-layer PnP + `ContainerId` + `USB00x` resolution, and verify rejection (`IDENTITY_UNRESOLVED`) when `ContainerId` mismatches, when `USB00x` has no matching Spooler queue, or when two queues share the same `USB00x` port. |
| **AC-04 — Room Registration** | **TESTABLE** | Automated tests register 10 distinct serials, assert rejection of duplicate serials and duplicate room names, verify restart persistence, and test corrupt-JSON quarantine behavior. |
| **AC-05 — Automatic Switching** | **TESTABLE** | Integration tests verify switch decision when 1 registered serial is present, verify `GetDefaultPrinterW` read-back verification, verify idempotency on duplicate arrival events, and verify 0 calls to `SetDefaultPrinterW` for unknown or unresolved devices. |
| **AC-06 — Multiple Device Safety** | **TESTABLE** | Integration test simulates 2 simultaneous `Present = True` Canon G2010 serials (`9FDE37` + `25473A`), asserts state `MULTIPLE_DEVICES_BLOCKED`, asserts 0 calls to `SetDefaultPrinterW`, and verifies recovery when one device is removed. |
| **AC-07 — Disconnect Safety** | **TESTABLE** | Integration test simulates removal during `RESOLVING` and during `ACTIVE`, verifying token cancellation, state transition to `IDLE`, and zero fallback `SetDefaultPrinterW` calls. |
| **AC-08 — System Tray** | **TESTABLE** | Verified via UI lifecycle test: Tray context menu actions (Open Main Window, Registration, Diagnostics, Pause/Resume toggle, Clean Exit). |
| **AC-09 — Reliability** | **TESTABLE** | Stress test firing 50 rapid arrival/removal signals out-of-order confirms zero unhandled exceptions, zero false switches, and accurate structured log entries. |
| **AC-10 — Security & Permission Boundaries** | **TESTABLE** | Verify `<requestedExecutionLevel level="asInvoker" uiAccess="false" />` in application manifest, zero network socket calls (`System.Net.Http` unused), and zero Registry/Spooler writes during Dry Run mode. |

---

## 8. Missing Requirements, Contradictions, and Security Risks

1. **Potential UX Gap — Historical PnP Pre-Registration vs. Live-Only Registration (`WP-04`)**:
   - Phase 0 proved that 6 physical Canon G2010 printers are *already* recorded in Windows PnP with full 4-layer queue mappings (including `9FDE37` $\rightarrow$ `Canon ห้องป.2` on `USB001`), even when unplugged.
   - If `WP-04` strictly requires a printer to be physically plugged in before the user can even see or pre-register it, the user cannot pre-register `9FDE37` (`Canon ห้องป.2`) while the printer is sitting in the classroom.
   - **Resolution**: In `WP-04`, show both **Currently Connected Device (Live)** and **Previously Connected Canon G2010 Devices Found in Windows PnP (Offline)**. Allow the user to pre-register or edit a room name for a verified historical PnP serial with explicit confirmation, while strictly enforcing that **automatic Default Printer switching (`WP-05`) only occurs when a device is physically connected (`Present == True`) and passes live 4-layer queue verification**.
2. **Win32 `HWND_BROADCAST` Deadlock Risk**:
   - If an application broadcasts `WM_SETTINGCHANGE` after `SetDefaultPrinterW` using synchronous `SendMessageW(HWND_BROADCAST, ...)`, a single unresponsive third-party window on the desktop will freeze the printer switcher thread forever.
   - **Resolution**: Must use `SendNotifyMessageW` or `SendMessageTimeoutW` with `SMTO_ABORTIFHUNG | SMTO_NORMAL` and a 500 ms timeout.
3. **Spooler Service Stopped / Restarting Edge Case**:
   - If the Windows Print Spooler service (`Spooler`) is stopped or restarting when a USB printer is plugged in, `EnumPrintersW` / `SetDefaultPrinterW` will fail with `RPC_S_SERVER_UNAVAILABLE` (`1722`).
   - **Resolution**: Catch Win32 Spooler RPC errors cleanly, transition to `SWITCH_FAILED` (or retry within the bounded resolution window), log the Win32 error code, and never crash.

---

## 9. 10-Printer Scalability Verification

Does the proposed architecture support **5–10 (or more) physical Canon PIXMA G2010 printers** on a single Windows PC?

- **Windows USB & PnP Layer**: **YES.** Each physical Canon G2010 has a 24-bit (6-hex-char) factory USB serial (`16,777,216` possible values; 6 already verified on this machine with zero collisions). Windows PnP creates an independent `USB\VID_04A9&PID_183A\<SERIAL>` node and unique `ContainerId` for every physical unit.
- **Windows `usbprint.sys` Dynamic Port Allocator**: **YES.** `usbprint.sys` allocates virtual ports `USB001`, `USB002`, ..., `USB255+` dynamically (`Port Number` is a 32-bit `DWORD` in Registry). This PC already has `USB001` through `USB011` allocated cleanly.
- **Windows Print Spooler Queues**: **YES.** Windows creates `Canon G2010 series (Copy N)` automatically for each unique USB serial, and users can rename each queue (e.g., `Canon ห้องป.1` .. `Canon ห้องป.10`) without breaking the `USB00x` port or `SWD\PRINTENUM\{GUID}` binding.
- **Application Performance at $N = 10..50$ Printers**: **YES.** Storing 10–50 registrations in `printers.json` is $< 15\text{ KB}$, and in-memory `CfgMgr32` PnP tree traversal across 50 historical printer nodes takes $< 5\text{ ms}$.

---

## 10. Prioritized Findings Report

| ID | Severity | Category | Finding Summary | Required Action / Condition |
|---|---|---|---|---|
| **H-01** | **HIGH** | Toolchain / Gate 2 | **`.NET 10 SDK` Is Not Yet Installed on Host**: `.NET 10.0.10` Runtimes (`Microsoft.NETCore.App` and `Microsoft.WindowsDesktop.App`) are installed, but `C:\Program Files\dotnet\sdk` is absent. | Include `.NET 10 SDK` installation in **Gate 2 (Development Approval)** before compiling source code. |
| **H-02** | **HIGH** | Concurrency / PnP Timing | **Multi-Layer USB Enumeration Asynchrony**: `USB Composite` $\rightarrow$ `MI_01` $\rightarrow$ `USBPRINT` $\rightarrow$ `PrintQueue` nodes arrive across a 300–1500 ms window. A single check after one notification can hit a half-enumerated tree. | Implement a generation-stamped `800 ms` debounce timer plus a bounded staged retry loop in `RESOLVING` (up to 6 polls $\times$ `500 ms`) with instant cancellation on device removal. |
| **H-03** | **HIGH** | Windows 10/11 Compatibility | **`"Let Windows manage my default printer"` (`LegacyDefaultPrinterMode`)**: If set to `0` on a target PC, Windows overrides the default printer whenever a user prints to PDF/another queue. (Currently `1` on this host). | Add a read-only check of `HKCU\Software\Microsoft\Windows NT\CurrentVersion\Windows\LegacyDefaultPrinterMode`. If `0`, surface a clear non-intrusive warning in the UI/Diagnostics without silently altering the Registry. |
| **M-01** | **MEDIUM** | UX / Registration (`WP-04`) | **Pre-Registration of the 6 Known Historical PnP Printers**: 6 physical Canon G2010 units are already in Windows PnP (`9FDE37` = `Canon ห้องป.2`, plus 5 others), currently unplugged. | Allow `WP-04` Registration UI to list both **Live Connected** and **Known Historical PnP Canon G2010** devices (badged `Offline`) so the user can assign/edit room labels anytime, while requiring live `Present == True` verification before switching. |
| **M-02** | **MEDIUM** | Performance / API Choice | **WMI `Win32_PnPEntity` Latency vs. `CfgMgr32.dll`**: WMI PnP queries take 400–1200 ms and require extra method calls for `DEVPKEY_Device_Parent` / `ContainerId`. | Use Win32 `CfgMgr32.dll` P/Invoke (`CM_Locate_DevNodeW`, `CM_Get_DevNode_Status`, `CM_Get_Child`, `CM_Get_DevNode_PropertyW`) behind an `IPnpDeviceEnumerator` abstraction. |
| **M-03** | **MEDIUM** | Win32 API Safety | **`HWND_BROADCAST` Hang Risk**: Synchronous `SendMessageW(HWND_BROADCAST, WM_SETTINGCHANGE, ...)` hangs if any desktop process has an unresponsive window procedure. | Use `SendMessageTimeoutW` (`SMTO_ABORTIFHUNG`, 500 ms timeout) or `SendNotifyMessageW` after `SetDefaultPrinterW`. |
| **M-04** | **MEDIUM** | State Machine (`Section 4`) | **Post-Registration & Post-Pause Transitions**: Need explicit transition rules when a user registers an `UNKNOWN_DEVICE` while connected, or resumes from `PAUSED`. | Specify that completing registration of a currently connected device immediately triggers `RESOLVING` $\rightarrow$ `READY` $\rightarrow$ `SWITCHING` $\rightarrow$ `ACTIVE`, and resuming from `PAUSED` triggers a fresh PnP scan. |
| **M-05** | **MEDIUM** | Spooler State (`WP-05`) | **Spooler `WorkOffline` / Pooled Port Edge Cases**: A queue assigned to pooled ports (`"USB001,USB003"`) is ambiguous; a queue with `WorkOffline = True` may briefly lag behind USB arrival. | Reject pooled multi-port queues (`IDENTITY_UNRESOLVED`). Wait briefly for `WorkOffline` to clear during `RESOLVING`, and surface a warning if the queue remains marked "Use Printer Offline" in Windows Spooler. |
| **L-01** | **LOW** | Configuration (`WP-09`) | **Corrupted JSON Recovery**: Need deterministic naming when quarantining malformed `printers.json`. | Quarantine malformed config to `printers.corrupted.<yyyyMMdd-HHmmss>.json`, preserve `printers.json.bak`, and provide a UI restore action. |
| **L-02** | **LOW** | Single Instance (`WP-10`) | **Second Instance UX**: If the app is already running in the System Tray and the user double-clicks the desktop shortcut again, exiting silently can confuse users. | Signal the running instance via a named `EventWaitHandle` (`Local\SchoolPrinterAutoSwitch_ShowWindow`) so the existing Tray instance opens and focuses its Main Window. |

---

## 11. Final Review Conclusion

### Verdict: **`APPROVED WITH CONDITIONS`**

The **Phase 1 Implementation Plan & Acceptance Criteria (v1.0)** is **APPROVED WITH CONDITIONS** for progression to **Gate 1 (Architecture Approval)** and **Gate 2 (Development Approval)** upon user sign-off on the conditions in Section 10 (specifically: authorizing `.NET 10 SDK` installation at Gate 2, and adopting the `CfgMgr32` PnP enumeration, staged resolution retry, `SendMessageTimeoutW`, and historical + live registration UX refinements).

> **Gate Enforcement Notice**: Per Section 10 of the Phase 1 Plan, no source code, project files, or SDK installations have been executed. Waiting for explicit user approval of **Gate 1 & Gate 2** before starting implementation.

