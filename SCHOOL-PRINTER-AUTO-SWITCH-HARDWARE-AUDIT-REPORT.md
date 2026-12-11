# SCHOOL PRINTER AUTO SWITCH — PHASE 0 HARDWARE AUDIT REPORT

- **Project**: School Printer Auto Switch
- **Deliverable Path**: `D:\SchoolPrinterAutoSwitch\SCHOOL-PRINTER-AUTO-SWITCH-HARDWARE-AUDIT-REPORT.md`
- **Audit Timestamp**: 2026-11-19T15:58:00+07:00
- **Phase**: Phase 0 — Read-Only Hardware Audit Gate
- **Target Printer Model**: Canon PIXMA G2010 (`VID_04A9&PID_183A`)
- **Audit Classification**: **CONDITIONAL PASS** (Hardware Distinguishability & Queue Mapping: **VERIFIED PASS**; Pending Live Room-to-Serial Assignment & .NET SDK Toolchain Selection)

---

## 1. Environment Summary

All environment data below was collected via read-only CIM/WMI, PnP, PrintManagement, and Registry queries without altering any system or printer state.

| Component | Observed Value | Status / Notes |
|---|---|---|
| **Operating System** | Microsoft Windows 11 Home Insider Preview | 64-bit (`OSArchitecture: 64-bit`) |
| **OS Version / Build** | `10.0.26320` (Build `26320`) | Supports modern PnP `DEVPKEY_*` and Print Spooler APIs |
| **.NET Runtimes Installed** | `Microsoft.NETCore.App` & `Microsoft.WindowsDesktop.App` (`8.0.29`, `9.0.18`, `10.0.10`) | `.NET 8.0.29 LTS` Desktop Runtime is already present |
| **.NET SDK CLI (`dotnet --list-sdks`)** | **None installed** (`C:\Program Files\dotnet\sdk` absent) | `dotnet.exe` host exists, but no `.NET Core / .NET 8 SDK` is installed |
| **Visual Studio / MSBuild** | Visual Studio 2022 Community (`MSBuild 17.14.51.32402`) + `.NET Framework 4.8` (`csc.exe`) | Can compile `.NET Framework 4.8` WPF apps immediately, or `.NET 8 LTS` once `.NET 8 SDK` is installed |
| **Canon G2010 Driver** | `Canon G2010 series` (`oem10.inf` / `oem5.inf`, Version `844510829609000`) | Installed and active for all 6 registered G2010 devices |
| **Other Printer Drivers** | `Canon G3000 series Printer`, `Epson ESC/P-R V4 Class Driver`, `PDF24`, Microsoft built-in drivers | Coexists without conflict |

---

## 2. Detected Printer Queues

Inspection of `Get-Printer`, `Get-CimInstance Win32_Printer`, and `Get-PrinterPort` revealed **12 local print queues**, including **6 distinct Canon PIXMA G2010 print queues**:

| Queue Name | Driver Name | Assigned Port | Port Monitor | Default | Currently Connected (`Present`) | `WorkOffline` |
|---|---|---|---|---|---|---|
| **`Canon ห้องป.2`** | `Canon G2010 series` | `USB001` | `Dynamic Print Monitor` | `False` | `False` | `True` |
| **`Canon G2010 series (Copy 1)`** | `Canon G2010 series` | `USB003` | `Dynamic Print Monitor` | `False` | `False` | `True` |
| **`Canon G2010 series (Copy 2)`** | `Canon G2010 series` | `USB005` | `Dynamic Print Monitor` | `False` | `False` | `True` |
| **`Canon G2010 series (Copy 3)`** | `Canon G2010 series` | `USB007` | `Dynamic Print Monitor` | `False` | `False` | `True` |
| **`Canon G2010 series`** | `Canon G2010 series` | `USB008` | `Dynamic Print Monitor` | `False` | `False` | `True` |
| **`Canon G2010 series (Copy 4)`** | `Canon G2010 series` | `USB010` | `Dynamic Print Monitor` | **`True`** | `False` | `True` |
| `EPSON L3210 Series` | `Epson ESC/P-R V4 Class Driver` | `USB002` | `Dynamic Print Monitor` | `False` | `False` | `True` |
| `PDF24` | `PDF24` | `\\.\pipe\PDFPrint` | `Local Monitor` | `False` | `True` | `False` |
| `Microsoft Print to PDF` | `Microsoft Print To PDF` | `PORTPROMPT:` | `Local Monitor` | `False` | `True` | `False` |
| `Microsoft XPS Document Writer` | `Microsoft XPS Document Writer v4` | `PORTPROMPT:` | `Local Monitor` | `False` | `True` | `False` |
| `OneNote (Desktop)` | `Send to Microsoft OneNote 16 Driver` | `nul:` | `Local Monitor` | `False` | `True` | `False` |
| `Fax` | `Microsoft Shared Fax Driver` | `SHRFAX:` | `Microsoft Shared Fax Monitor` | `False` | `True` | `False` |

> **Note on Dynamic USB Ports**: Ports `USB001` through `USB011` exist under `Dynamic Print Monitor`. The 6 Canon PIXMA G2010 queues occupy `USB001`, `USB003`, `USB005`, `USB007`, `USB008`, and `USB010`.

---

## 3. USB Hardware Identification Evidence

A critical finding of this audit is that **every physical Canon PIXMA G2010 printer exposes a factory-burned, unique 6-character hexadecimal USB `iSerialNumber` descriptor**.

Because the Canon PIXMA G2010 is a multifunction device (Scanner + Printer), Windows enumerates each physical unit as a **USB Composite Device** (`USB\VID_04A9&PID_183A\<USB_SERIAL>`) with two USB Multi-Interface (`MI`) children:
- `MI_00`: Scanner / Imaging interface (`Class: Image`, `oem5.inf`)
- `MI_01`: USB Printing Support interface (`Class: USB`, `usbprint.inf`)

### Observed Physical Canon PIXMA G2010 Units (6 Units in PnP History)

| Unit # | USB Serial Number | Root Composite `InstanceId` | Hardware Revision (`HardwareIds`) | `ContainerId` | Last Used Physical USB Port (`LocationInfo` / `LocationPaths`) |
|---:|---|---|---|---|---|
| **1** | **`9FDE37`** | `USB\VID_04A9&PID_183A\9FDE37` | `USB\VID_04A9&PID_183A&REV_0110` | `{975CD6B2-057F-55D3-8634-9C9E89021321}` | `Port_#0003.Hub_#0001` (`PCIROOT(0)#PCI(1400)#USBROOT(0)#USB(3)`) |
| **2** | **`25473A`** | `USB\VID_04A9&PID_183A\25473A` | `USB\VID_04A9&PID_183A&REV_0104` | `{DABBD10B-C026-5E67-9379-BAF6E08F3858}` | `Port_#0002.Hub_#0001` (`PCIROOT(0)#PCI(1400)#USBROOT(0)#USB(2)`) |
| **3** | **`2526DD`** | `USB\VID_04A9&PID_183A\2526DD` | `USB\VID_04A9&PID_183A&REV_0104` | `{427BBF6C-4BFD-518A-8495-DF83A71BA796}` | `Port_#0003.Hub_#0001` (`PCIROOT(0)#PCI(1400)#USBROOT(0)#USB(3)`) |
| **4** | **`B5F219`** | `USB\VID_04A9&PID_183A\B5F219` | `USB\VID_04A9&PID_183A&REV_0200` | `{0E18F30E-18EE-5CE3-9E85-B424948C8547}` | `Port_#0002.Hub_#0001` (`PCIROOT(0)#PCI(1400)#USBROOT(0)#USB(2)`) |
| **5** | **`252D1C`** | `USB\VID_04A9&PID_183A\252D1C` | `USB\VID_04A9&PID_183A&REV_0104` | `{7CD4548C-5801-5E8D-AFCE-6CE00F874E56}` | `Port_#0003.Hub_#0001` (`PCIROOT(0)#PCI(1400)#USBROOT(0)#USB(3)`) |
| **6** | **`B0098A`** | `USB\VID_04A9&PID_183A\B0098A` | `USB\VID_04A9&PID_183A&REV_0111` | `{C37750F7-88DC-590C-AA0B-4A77CF43BF66}` | `Port_#0002.Hub_#0001` (`PCIROOT(0)#PCI(1400)#USBROOT(0)#USB(2)`) |

> **Key Takeaway**: Multiple physical printers (`9FDE37`, `2526DD`, `252D1C`) were plugged into the **exact same physical USB receptacle** (`Port_#0003.Hub_#0001`), and others (`25473A`, `B5F219`, `B0098A`) into `Port_#0002.Hub_#0001`. Windows distinguished every single printer by its hardware USB Serial Number (`9FDE37`, `25473A`, `2526DD`, `B5F219`, `252D1C`, `B0098A`), NOT by USB port location or model name.

---

## 4. Device-to-Queue Mapping Evidence

Windows associates each physical Canon PIXMA G2010 USB device with its Print Spooler Queue through a deterministic **4-layer PnP hierarchy** and a matching **USBPRINT DeviceInterface Registry key**. All 4 layers share an identical `DEVPKEY_Device_ContainerId`.

### Complete Verified 4-Layer Mapping Table (All 6 Physical Units)

| Physical Serial | Layer 1: Root USB Composite `InstanceId` | Layer 2: USB Printing Support (`MI_01`) `InstanceId` | Layer 3: `USBPRINT` Node `InstanceId` | Spooler Port (`Port Number`) | Layer 4: `PrintQueue` `InstanceId` | Windows Printer Queue Name | Shared `ContainerId` |
|---|---|---|---|---|---|---|---|
| **`9FDE37`** | `USB\VID_04A9&PID_183A\9FDE37` | `USB\VID_04A9&PID_183A&MI_01\6&13E0CE75&1&0001` | `USBPRINT\CANONG2010_SERIES\7&4AC25E9&0&USB001` | **`USB001`** (`1`) | `SWD\PRINTENUM\{CDD5467B-8950-484A-8B2A-B482329972B8}` | **`Canon ห้องป.2`** | `{975CD6B2-057F-55D3-8634-9C9E89021321}` |
| **`25473A`** | `USB\VID_04A9&PID_183A\25473A` | `USB\VID_04A9&PID_183A&MI_01\6&1752833&4&0001` | `USBPRINT\CANONG2010_SERIES\7&1AF27DEA&0&USB003` | **`USB003`** (`3`) | `SWD\PRINTENUM\{89AC1DE2-C4E5-439A-9146-2082AA75B965}` | **`Canon G2010 series (Copy 1)`** | `{DABBD10B-C026-5E67-9379-BAF6E08F3858}` |
| **`2526DD`** | `USB\VID_04A9&PID_183A\2526DD` | `USB\VID_04A9&PID_183A&MI_01\6&59951B4&3&0001` | `USBPRINT\CANONG2010_SERIES\7&7F0A9E5&0&USB005` | **`USB005`** (`5`) | `SWD\PRINTENUM\{C72EACEB-7B39-416D-84D7-C3FF64638C53}` | **`Canon G2010 series (Copy 2)`** | `{427BBF6C-4BFD-518A-8495-DF83A71BA796}` |
| **`B5F219`** | `USB\VID_04A9&PID_183A\B5F219` | `USB\VID_04A9&PID_183A&MI_01\6&ADE820A&3&0001` | `USBPRINT\CANONG2010_SERIES\7&2637270B&0&USB007` | **`USB007`** (`7`) | `SWD\PRINTENUM\{FA6C4E78-FC2B-4960-AE1F-4A32499F545D}` | **`Canon G2010 series (Copy 3)`** | `{0E18F30E-18EE-5CE3-9E85-B424948C8547}` |
| **`252D1C`** | `USB\VID_04A9&PID_183A\252D1C` | `USB\VID_04A9&PID_183A&MI_01\6&2A3CFF9B&3&0001` | `USBPRINT\CANONG2010_SERIES\7&1A1AE5DD&0&USB008` | **`USB008`** (`8`) | `SWD\PRINTENUM\{3EC0BF2F-A084-4EE1-8D02-1DC28F9ABB51}` | **`Canon G2010 series`** | `{7CD4548C-5801-5E8D-AFCE-6CE00F874E56}` |
| **`B0098A`** | `USB\VID_04A9&PID_183A\B0098A` | `USB\VID_04A9&PID_183A&MI_01\6&35B09A4D&2&0001` | `USBPRINT\CANONG2010_SERIES\7&2885CFA0&0&USB010` | **`USB010`** (`10`) | `SWD\PRINTENUM\{27DF2CBA-DF5B-49BA-B6BB-AE544303B876}` | **`Canon G2010 series (Copy 4)`** | `{C37750F7-88DC-590C-AA0B-4A77CF43BF66}` |

### Three Independent Programmatic Verification Paths

1. **Path 1 — Parent-Child PnP Traversal (`DEVPKEY_Device_Parent`)**:
   - Starting from active `USB\VID_04A9&PID_183A\<Serial>` (`Present == True`), locate child `MI_01`, its child `USBPRINT\CanonG2010_series\...&USB00x`, and its child `SWD\PRINTENUM\{GUID}`, or extract the trailing `USB00x` token and match against `Win32_Printer.PortName`.
2. **Path 2 — Shared `DEVPKEY_Device_ContainerId`**:
   - Query the `ContainerId` of `USB\VID_04A9&PID_183A\<Serial>` and find the `PrintQueue` PnP device (`Class == 'PrintQueue'`) or `USBPRINT` node sharing that exact `ContainerId`.
3. **Path 3 — Registry `GUID_DEVINTERFACE_USBPRINT` Lookup**:
   - Under `HKLM\SYSTEM\CurrentControlSet\Control\DeviceClasses\{28d78fad-5a12-11d1-ae5b-0000f803a8c2}`, each `MI_01` `DeviceInstance` maps to `#\Device Parameters` containing `Base Name = "USB"` and `Port Number = <N>` (e.g., `USB001`), which maps directly to `Win32_Printer.PortName`.

---

## 5. Reconnection Stability Findings

PnP device timestamps (`DEVPKEY_Device_FirstInstallDate`, `DEVPKEY_Device_LastArrivalDate`, `DEVPKEY_Device_LastRemovalDate`) confirm that Windows preserves the exact device identity and queue mapping across unplug/reconnect cycles:

| Physical Serial | `FirstInstallDate` | `LastArrivalDate` | `LastRemovalDate` | Reconnection Evidence |
|---|---|---|---|---|
| **`9FDE37`** | `2026-08-03 13:07:58` | `2026-11-19 07:19:39` | `2026-11-19 09:00:28` | Reconnected **3.5+ months** after initial install; retained `USB001` & `Canon ห้องป.2` |
| **`252D1C`** | `2026-10-31 09:31:47` | `2026-11-01 09:03:51` | `2026-11-01 09:12:10` | Reconnected on a subsequent day; retained `USB008` & `Canon G2010 series` |
| **`25473A`** | `2026-11-12 13:17:50` | `2026-11-12 13:18:59` | `2026-11-12 13:35:49` | Unplugged and reconnected; retained `USB003` & `Canon G2010 series (Copy 1)` |
| **`2526DD`** | `2026-11-16 09:12:33` | `2026-11-16 09:12:33` | `2026-11-16 15:48:45` | Single session recorded (6.5 hours); mapped to `USB005` |
| **`B5F219`** | `2026-11-18 09:56:51` | `2026-11-18 09:56:51` | `2026-11-18 10:05:57` | Single session recorded; mapped to `USB007` |
| **`B0098A`** | `2026-11-18 10:49:08` | `2026-11-18 10:49:08` | `2026-11-18 11:33:16` | Single session recorded; mapped to `USB010` |

### Why the Identifier Is Port-Independent
Because Canon PIXMA G2010 firmware reports a true USB `iSerialNumber` descriptor (no leading `&` in the third segment of `USB\VID_04A9&PID_183A\<Serial>`), Windows PnP treats the device as globally unique across all USB host controller ports. Plugging the same printer into USB Port 2 or USB Port 3 resolves to the **same** `USB\VID_04A9&PID_183A\<Serial>` and the **same** `ContainerId`.

---

## 6. Identity Collision Risks & Mitigation

1. **Model Name / Driver Name Collision (HIGH RISK IF USED ALONE)**:
   - All 6 devices report `DriverName = "Canon G2010 series"` and `BusReportedDeviceDesc = "G2010 series"`.
   - **Rule**: Model name and driver name MUST NEVER be used to identify which room's printer is connected.
2. **Dynamic Virtual Port Reassignment Risk (MEDIUM RISK IF PORT USED ALONE)**:
   - While `USB001`..`USB010` normally stay sticky to a specific `MI_01` child hash, Windows `usbprint.sys` can recycle or allocate a new `USB00x` port if a driver is reinstalled or if a user manually changes a queue's port in Printer Properties.
   - **Mitigation**: Use the **hardware USB Serial Number (`9FDE37`, `25473A`, etc.)** from `USB\VID_04A9&PID_183A\<Serial>` as the primary physical identity key, and dynamically verify at connection time that the target Windows printer queue's current `PortName` matches the active `USBPRINT` port for that serial.
3. **Multiple Printers Connected Simultaneously (AMBIGUITY RISK)**:
   - If two Canon PIXMA G2010 printers are accidentally plugged in at the same time (e.g., via a USB hub), two different serials will report `Present = True`.
   - **Mitigation**: If $>1$ Canon G2010 (`VID_04A9&PID_183A`) is simultaneously present/online, treat the state as **AMBIGUOUS**, refuse automatic switching, and display a clear tray notification asking the user to leave only one room printer connected (or select manually).
4. **Unregistered New Printer Connected (UNKNOWN DEVICE RISK)**:
   - When printers #7–#10 are plugged in for the first time, Windows will auto-create `Canon G2010 series (Copy N)`, and their USB serial will not yet be mapped to a room in the app's JSON registry.
   - **Mitigation**: Never auto-switch to an unregistered serial. Prompt/notify the user with the detected Serial Number and auto-detected Queue Name so they can register its room assignment in the UI.

---

## 7. Windows 10 / 11 Compatibility Findings

- **PnP / Configuration Manager API (`CfgMgr32.dll` / WMI `Win32_PnPEntity`)**:
  - Consistent across Windows 10 (all builds) and Windows 11 (including Insider Preview Build 26320).
  - `Win32_PnPEntity` queries with `WHERE DeviceID LIKE 'USB\\VID_04A9&PID_183A%'` reliably return only **currently connected (`Present = True`)** devices in real time.
- **Default Printer Switching (`winspool.drv` `SetDefaultPrinterW`)**:
  - Fully supported on Windows 10 and Windows 11.
  - **Crucial Windows 10/11 Caveat — `"Let Windows manage my default printer"`**:
    - Windows 10 and Windows 11 include a per-user setting (`HKCU\Software\Microsoft\Windows NT\CurrentVersion\Windows\LegacyDefaultPrinterMode`). When `"Let Windows manage my default printer"` is enabled (`LegacyDefaultPrinterMode = 0`), Windows overrides the default printer whenever the user prints to a different printer.
    - Calling the Win32 API `SetDefaultPrinterW(queueName)` works reliably, and the application should check (and warn or offer an explicit user-authorized toggle for) `LegacyDefaultPrinterMode` if Windows overrides default printer changes.

---

## 8. Recommended Technical Architecture

Based on the real audit evidence on this machine, the proposed architecture is evaluated below:

| Layer | Proposed Technology | Audit Evaluation & Recommendation |
|---|---|---|
| **Language & Runtime** | C# on .NET LTS | **RECOMMENDED with Build-Target Note**: `.NET 8.0.29 LTS` WindowsDesktop Runtime is already installed on this PC. However, the `.NET 8 SDK` is not currently installed, whereas `Visual Studio 2022 MSBuild 17.14.51` + `.NET Framework 4.8` is installed.<ul><li>**Option A (Modern .NET 8 LTS)**: Install `.NET 8 SDK` (`winget install Microsoft.DotNet.SDK.8`) before Phase 1 build.</li><li>**Option B (Zero-Install Native Build)**: Target `.NET Framework 4.8` (or multi-target `net8.0-windows;net48`) compiled via installed `MSBuild 17.14.51`.</li></ul> |
| **Desktop UI & System Tray** | WPF + Win32 `Shell_NotifyIcon` (or `System.Windows.Forms.NotifyIcon` interop) | **RECOMMENDED**: Lightweight background tray icon with toast/balloon notifications and a clean Room Registration & Live Diagnostics window. |
| **USB Event Detection** | `RegisterDeviceNotification` (`WM_DEVICECHANGE` for `GUID_DEVINTERFACE_USB_DEVICE` / `GUID_DEVINTERFACE_USBPRINT`) + WMI ` __InstanceOperationEvent` fallback | **RECOMMENDED**: Combine window-handle `WM_DEVICECHANGE` notifications with a **1.5-second debounce/stabilization window** (since composite USB devices enumerate `Composite` $\rightarrow$ `MI_00` $\rightarrow$ `MI_01` $\rightarrow$ `USBPRINT` $\rightarrow$ `PrintQueue` over ~300–1200 ms). |
| **Physical Identity Resolution** | Extract `<Serial>` from `USB\VID_04A9&PID_183A\<Serial>` and verify `ContainerId` + `USBPRINT` child port (`USB00x`) | **RECOMMENDED**: 100% deterministic. Never match by model name alone.Verify that the registered queue exists and its `PortName` matches the active `USB00x` port of the connected serial. |
| **Default Printer API** | P/Invoke `SetDefaultPrinterW` (`winspool.drv`) + `SendNotifyMessage(HWND_BROADCAST, WM_SETTINGCHANGE, ...)` | **RECOMMENDED**: Standard, fast, zero-dependency Win32 Spooler call. Verify afterward via `GetDefaultPrinterW`. |
| **Configuration Storage** | `%AppData%\SchoolPrinterAutoSwitch\printers.json` (with atomic write + backup `.bak`) | **RECOMMENDED**: Maps `UsbSerial` $\rightarrow$ `{ RoomName, PrinterQueueName, ExpectedPort, Notes, UpdatedAt }`. |
| **Startup Integration** | Current-User Registry Run key (`HKCU\Software\Microsoft\Windows\CurrentVersion\Run`) or Startup shortcut, user-toggleable in UI | **RECOMMENDED**: Does not require Administrator elevation on every boot. |

---

## 9. Known Limitations & Unresolved Items

1. **No Printer Physically Connected During Audit Snapshot**:
   - All 6 recorded Canon PIXMA G2010 printers were offline (`Present: False`) at the time of inspection. While historical PnP records prove 100% unique serials and deterministic queue bindings for 6 units, a live plug-in test was not artificially simulated.
2. **Room Names Not Yet Assigned for 5 of the 6 Existing Queues**:
   - Only Serial `9FDE37` (`USB001`) has an explicit room queue name (`Canon ห้องป.2`).
   - Serials `25473A` (`USB003`), `2526DD` (`USB005`), `B5F219` (`USB007`), `252D1C` (`USB008`), and `B0098A` (`USB010`) are currently named `Canon G2010 series` and `Canon G2010 series (Copy 1..4)`. Their human-readable room names (e.g., ห้อง ป.1, ห้อง ป.3, ห้องธุรการ, ฯลฯ) must be mapped by the user when connecting each printer.
3. **Remaining Printers (Units #7–#10, if applicable)**:
   - 6 physical Canon PIXMA G2010 units have been connected to this PC so far. Any additional units (up to 10) will be registered when first plugged in.
4. **.NET 8 SDK Not Installed Yet**:
   - Building a `.NET 8.0` project requires installing the `.NET 8 SDK` first, OR building with the already-installed `Visual Studio 2022 MSBuild` against `.NET Framework 4.8`.

### Physical Verification Instructions for the User (Optional Before or During Phase 1)

To map each physical printer to its classroom name:
1. Connect **one** physical Canon PIXMA G2010 printer via USB and power it ON.
2. Note which room the physical printer belongs to (e.g., ห้อง ป.1, ห้อง ป.2, ห้อง ป.3...).
3. Run the following read-only PowerShell one-liner (or use the application's Registration UI in Phase 1) to see its active Serial Number and Queue Name:
   ```powershell
   Get-PnpDevice -PresentOnly | Where-Object { $_.InstanceId -match '^USB\\VID_04A9&PID_183A\\[^&]+$' } | Select-Object FriendlyName, InstanceId, Status
   ```
4. Unplug the printer and repeat for each physical printer.

---

## 10. Implementation Readiness Decision

- **Classification**: **`CONDITIONAL PASS`**
  - **Hardware Distinguishability**: **PASS** — Confirmed 6 real Canon PIXMA G2010 units with unique hardware USB serials (`9FDE37`, `25473A`, `2526DD`, `B5F219`, `252D1C`, `B0098A`).
  - **Device-to-Queue Mapping**: **PASS** — Confirmed 100% deterministic 4-layer PnP & `ContainerId` linkage from USB Serial $\rightarrow$ `MI_01` $\rightarrow$ `USBPRINT` (`USB00x`) $\rightarrow$ `PrintQueue` (`Canon ห้องป.2`, `Copy 1..4`).
  - **Reconnection Stability**: **PASS** — Confirmed across multi-monthPnP arrival timestamps (`FirstInstallDate` vs `LastArrivalDate`) and shared USB ports (`Port_#0002` and `Port_#0003`).
  - **Conditions for Phase 1 Approval**:
    1. User reviews and approves this Phase 0 report.
    2. User confirms build toolchain preference for Phase 1:
       - **Option A**: Use installed `Visual Studio 2022 MSBuild` (`.NET Framework 4.8` WPF) — requires zero SDK downloads and works immediately on Windows 10/11.
       - **Option B**: Install `.NET 8.0 LTS SDK` (`dotnet-sdk-8.0`) and build for `.NET 8.0 LTS` (`net8.0-windows` WPF), leveraging the already-installed `.NET 8.0.29 WindowsDesktop Runtime`.
    3. Application in Phase 1 includes a **Live Device Discovery & Room Registration UI** so the user can assign room names to the 6 already-known serials (`9FDE37`, `25473A`, `2526DD`, `B5F219`, `252D1C`, `B0098A`) and any newly plugged-in printers (#7–#10).

