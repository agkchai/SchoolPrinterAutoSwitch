using System.IO;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using SchoolPrinterAutoSwitch.Core;

namespace SchoolPrinterAutoSwitch.UI;

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum AppLanguage
{
    Thai,
    English
}

/// <summary>
/// Manages real-time Thai / English UI localization for MainWindow and SystemTrayService.
/// Persists user language preference to %AppData%\SchoolPrinterAutoSwitch\ui-settings.json
/// ONLY when not running in Dry-Run mode (strictly honoring DEV02-F-01 zero-write Dry-Run isolation).
/// Contains zero native P/Invoke calls.
/// </summary>
public sealed class LocalizationService
{
    private sealed record UiSettingsDocument(
        [property: JsonPropertyName("language")] AppLanguage Language);

    private readonly object _lock = new();
    private readonly string _settingsFilePath;
    private readonly bool _isReadOnlyDryRun;
    private AppLanguage _currentLanguage;

    public event EventHandler<AppLanguage>? LanguageChanged;

    public AppLanguage CurrentLanguage
    {
        get
        {
            lock (_lock)
            {
                return _currentLanguage;
            }
        }
    }

    public bool IsThai => CurrentLanguage == AppLanguage.Thai;

    public LocalizationService(string? customDirectoryPath = null, bool isReadOnlyDryRun = false, AppLanguage defaultLanguage = AppLanguage.Thai)
    {
        _isReadOnlyDryRun = isReadOnlyDryRun;
        string dir = string.IsNullOrWhiteSpace(customDirectoryPath)
            ? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "SchoolPrinterAutoSwitch")
            : customDirectoryPath;

        _settingsFilePath = Path.Combine(dir, "ui-settings.json");
        _currentLanguage = TryLoadSavedLanguage(defaultLanguage);
    }

    public void SetLanguage(AppLanguage language)
    {
        bool changed;
        lock (_lock)
        {
            changed = _currentLanguage != language;
            _currentLanguage = language;
        }

        if (!_isReadOnlyDryRun)
        {
            TrySaveLanguage(language);
        }

        if (changed)
        {
            LanguageChanged?.Invoke(this, language);
        }
    }

    public AppLanguage ToggleLanguage()
    {
        var next = CurrentLanguage == AppLanguage.Thai ? AppLanguage.English : AppLanguage.Thai;
        SetLanguage(next);
        return next;
    }

    public string T(string thaiText, string englishText) => IsThai ? thaiText : englishText;

    public string WindowTitle => T(
        "โปรแกรมสลับเครื่องพิมพ์โรงเรียนอัตโนมัติ — Canon PIXMA G2010 (โหมดเครื่องพิมพ์ครั้งละ 1 เครื่อง)",
        "School Printer Auto Switch — Canon PIXMA G2010 (Single-Printer Mode)");

    public string PrintGuidanceNote => T(
        "คำแนะนำ: กรุณารอให้แถบสถานะเป็นสีเขียว 'พร้อมใช้งาน — พร้อมสั่งพิมพ์' ก่อนกดสั่งพิมพ์ หากเปิดหน้าต่าง Print ค้างไว้ใน Word/Chrome/Acrobat ให้ปิดแล้วเปิดใหม่",
        "Note: Wait for green 'Active — Ready to Print' before clicking Print. If a Print dialog was already open in Word/Chrome/Acrobat, close and reopen it.");

    public string LanguageToggleButtonText => IsThai ? "🌐 EN" : "🌐 ไทย";
    public string LanguageToggleTooltip => T("สลับภาษาเป็น English", "Switch language to ภาษาไทย");
    public string ReVerifyButtonText => T("ตรวจสอบเครื่องพิมพ์ตอนนี้", "Re-Verify Printer Now");
    public string PauseButtonText => T("หยุดสลับอัตโนมัติ", "Pause Switching");
    public string ResumeButtonText => T("กลับมาทำงานต่อ", "Resume Switching");
    public string HideToTrayButtonText => T("ย่อลงถาดระบบ", "Minimize to Tray");

    public string Section1Header => T("1. เครื่องพิมพ์ที่เชื่อมต่ออยู่ (Stage A & B)", "1. Connected Physical Printer (Stage A & B)");
    public string Section2Header => T("2. ห้องที่ลงทะเบียนและคิวที่จับคู่ได้", "2. Registered Room & Resolved Queue");
    public string Section3Header => T("3. เครื่องพิมพ์หลักของ Windows และนโยบาย", "3. Windows Default Printer & Policy");

    public string ConfirmLiveBindingButtonText => T("ยืนยันการผูกห้องนี้", "Confirm Live Room Binding");
    public string ConfirmQueueRebindButtonText => T("ยืนยันชื่อคิวใหม่", "Confirm New Queue Name");

    public string DiscoveredPrintersHeader => T(
        "เครื่องพิมพ์ Canon G2010 ที่ตรวจพบ (กำลังเสียบอยู่ และ ประวัติใน Windows PnP)",
        "Discovered Canon G2010 Printers (Live Connected & Offline Historical PnP)");
    public string RefreshPnpListButtonText => T("รีเฟรชรายการ PnP", "Refresh PnP List");

    public string RegistrationWorkflowHeader => T(
        "ลงทะเบียนห้องเรียน (1 ซีเรียล ↔ 1 ห้อง ↔ 1 คิว)",
        "Room Registration Workflow (1-to-1 Serial ↔ Room ↔ Queue)");
    public string LabelUsbSerial => T("หมายเลขซีเรียล USB:", "USB Serial Number:");
    public string LabelRoomName => T("ชื่อห้องเรียน:", "Room Name:");
    public string LabelOwnedQueue => T("ชื่อคิวเครื่องพิมพ์:", "Owned Queue Name:");
    public string OverwriteConfirmCheckText => T("ยืนยันการแก้ไขข้อมูลซีเรียล/ห้องเดิม", "Confirm updating existing serial/room binding");
    public string SaveRegistrationButtonText => T("บันทึกการลงทะเบียน", "Save Room Registration");
    public string DeleteRegistrationButtonText => T("ลบซีเรียลที่เลือก", "Delete Selected Serial");
    public string RestoreBackupButtonText => T("กู้คืนไฟล์สำรอง .bak", "Restore Validated .bak");
    public string DefaultRegistrationFeedback => T(
        "เลือกเครื่องพิมพ์จากรายการด้านซ้ายเพื่อกรอกซีเรียล USB และชื่อคิวอัตโนมัติ",
        "Select a printer on the left to populate its USB Serial and Queue.");

    public string DiagnosticLogsHeader => T(
        "บันทึกระบบล่าสุด (CONFIGRET Hex/Dec, รหัส Win32 และสถานะการทำงาน)",
        "Recent Structured Diagnostic Logs (CONFIGRET Hex/Dec, Win32 Codes, & State Transitions)");

    // Tray Menu Items
    public string TrayOpenMainWindow => T("เปิดหน้าต่างสถานะและลงทะเบียนห้อง", "Open Main Status & Room Registration Window");
    public string TrayReVerifyNow => T("ตรวจสอบเครื่องพิมพ์ตอนนี้", "Re-Verify Current Printer Now");
    public string TrayPauseSwitching => T("หยุดการสลับเครื่องพิมพ์อัตโนมัติ", "Pause Automatic Switching");
    public string TrayResumeSwitching => T("เริ่มการสลับเครื่องพิมพ์อัตโนมัติต่อ", "Resume Automatic Switching");
    public string TrayAutoStart => T("เปิดทำงานอัตโนมัติเมื่อเปิดเครื่อง (Auto Start)", "Auto-Start on Windows Login");
    public string TrayLanServer => T("Built-in LAN Print Server (พอร์ต 9100 / เว็บ 9180)", "Built-in LAN Print Server (Port 9100 / Web 9180)");
    public string TraySwitchLanguage => T("สลับภาษา: ไทย → English", "Switch Language: English → ไทย");
    public string TrayExit => T("ออกจากโปรแกรม", "Exit School Printer Auto Switch");

    // Auto-Start & LAN Printer Server UI Strings
    public string Section4Header => T(
        "4. การทำงานเบื้องหลัง & ระบบ Printer Server ในวง LAN",
        "4. Background Auto-Start & LAN Printer Server");
    public string AutoStartCheckBoxText => T(
        "เปิดทำงานเบื้องหลังอัตโนมัติเมื่อเปิดเครื่อง (Auto Start)",
        "Auto-Start Minimized on Windows Login");
    public string LabelShareName => T("ชื่อแชร์ LAN:", "Share Name:");
    public string EnableWindowsShareButtonText => T("เปิดแชร์ Windows LAN", "Enable Windows Share");
    public string DisableWindowsShareButtonText => T("ปิดแชร์ Windows LAN", "Disable Windows Share");
    public string StartLanServerButtonText => T("เปิด Built-in Print Server", "Start Built-in Print Server");
    public string StopLanServerButtonText => T("หยุด Built-in Print Server", "Stop Built-in Print Server");
    public string OpenWebPortalButtonText => T("เปิดหน้าเว็บสั่งพิมพ์", "Open Web Print Portal");

    // Modern UI Menu & Hero Strings
    public string HeaderSubtitle => T("ระบบจัดการเครื่องพิมพ์อัตโนมัติ สำหรับโรงเรียน", "Automatic School Printer Management System");
    public string HeaderTagline => T("พร้อมใช้งาน... อัตโนมัติ", "Ready... Automatically");
    public string MenuButtonText => T("⚙ เมนู ▾", "⚙ Menu ▾");
    public string MenuSettingsText => T("ตั้งค่าเริ่มต้น (ทะเบียนห้องเรียน)", "Initial Settings (Room Registration)");
    public string MenuLogsText => T("ดูบันทึกการทำงาน (LOG)", "View Activity Logs (LOG)");
    public string MenuAboutText => T("เกี่ยวกับโปรแกรม", "About Program");
    public string MenuExitText => T("ออกจากโปรแกรม", "Exit Program");

    public string HeroActiveBadge => T("พร้อมใช้งาน", "Ready");
    public string HeroWaitingBadge => T("รอเชื่อมต่อ", "Waiting");
    public string HeroActionBadge => T("ต้องดำเนินการ", "Action Needed");
    public string HeroBlockedBadge => T("หยุดชั่วคราว / บล็อก", "Blocked / Paused");
    public string HeroPrinterTitle => T("เครื่องพิมพ์ที่ใช้งาน", "Active Printer");
    public string HeroConnectedPill => T("เชื่อมต่อแล้ว", "Connected");
    public string HeroDisconnectedPill => T("ยังไม่เชื่อมต่อ", "Disconnected");
    public string HeroConnectionUsb => T("ผ่าน USB", "Via USB");
    public string HeroRoomLabel => T("ห้องเรียน :", "Room :");
    public string HeroSerialLabel => T("เครื่อง :", "Serial :");

    public string CardAutoStartTitle => "Auto Start";
    public string CardAutoStartDesc => T("เปิดพร้อม Windows", "Start with Windows");
    public string CardSharingTitle => "Printer Sharing";
    public string CardSharingDesc => T("แชร์เครื่องพิมพ์ผ่าน LAN", "Share printer over LAN");
    public string CardServerTitle => "Print Server";
    public string CardServerDesc => T("รับงานพิมพ์จากเครื่องลูก", "Accept LAN print jobs");

    public string NetworkBarTitle => T("สถานะระบบเครือข่าย", "Network Status");
    public string NetworkLanOkBadge => T("LAN ปกติ", "LAN Ready");
    public string NetworkLanOfflineBadge => T("ไม่มีเครือข่าย", "No LAN");
    public string FooterAutoMode => T("ระบบทำงานอัตโนมัติ", "Automatic Mode");
    public string FooterPausedMode => T("หยุดสลับชั่วคราว", "Paused Mode");

    public string GetLocalizedStatusLabel(ApplicationState state, string? roomName, string? queueName)
    {
        if (!IsThai)
        {
            return DeviceChangeCoordinator.GetUiStatusLabel(state, roomName, queueName);
        }

        return state switch
        {
            ApplicationState.Idle => "ว่าง — ยังไม่ได้เชื่อมต่อเครื่องพิมพ์",
            ApplicationState.DeviceDetected => "กำลังตรวจสอบเครื่องพิมพ์ — กรุณาอย่าเพิ่งสั่งพิมพ์ (รอการเชื่อมต่อ USB...)",
            ApplicationState.Resolving => "กำลังตรวจสอบเครื่องพิมพ์ — กรุณาอย่าเพิ่งสั่งพิมพ์ (กำลังยืนยันซีเรียลและคิว...)",
            ApplicationState.Ready => "กำลังตรวจสอบเครื่องพิมพ์ — กรุณาอย่าเพิ่งสั่งพิมพ์ (ยืนยันแล้ว เตรียมสลับคิว)",
            ApplicationState.Switching => "กำลังสลับเครื่องพิมพ์ — กรุณารอสักครู่ (กำลังอัปเดตเครื่องพิมพ์หลัก...)",
            ApplicationState.Active => $"พร้อมใช้งาน — พร้อมสั่งพิมพ์ (ห้อง: {roomName ?? "ไม่ระบุ"} / {queueName ?? "ไม่ระบุ"})",
            ApplicationState.UnknownDevice => "ต้องดำเนินการ — ยังไม่ได้ลงทะเบียนห้อง (หรือรอการยืนยันเครื่อง)",
            ApplicationState.IdentityUnresolved => "บล็อกการทำงาน — ไม่สามารถยืนยันตัวตนหรือคิวเครื่องพิมพ์ได้",
            ApplicationState.MultipleDevicesBlocked => "บล็อกการทำงาน — เชื่อมต่อเครื่องพิมพ์ Canon G2010 มากกว่า 1 เครื่อง",
            ApplicationState.SwitchFailed => "เกิดข้อผิดพลาด — สลับเครื่องพิมพ์หลักไม่สำเร็จ",
            ApplicationState.Paused => "หยุดชั่วคราว — ปิดการสลับเครื่องพิมพ์อัตโนมัติ",
            _ => state.ToString()
        };
    }

    public string GetLocalizedTrayTooltip(ApplicationState state, string? roomName, string? queueName)
    {
        if (!IsThai)
        {
            return DeviceChangeCoordinator.GetTrayTooltipText(state, roomName, queueName);
        }

        string raw = state switch
        {
            ApplicationState.Idle => "เครื่องพิมพ์โรงเรียน: ว่าง (ไม่ได้เสียบ)",
            ApplicationState.DeviceDetected or ApplicationState.Resolving or ApplicationState.Ready => "เครื่องพิมพ์โรงเรียน: กำลังตรวจสอบ — รอสักครู่",
            ApplicationState.Switching => "เครื่องพิมพ์โรงเรียน: กำลังสลับคิว — รอสักครู่",
            ApplicationState.Active => $"เครื่องพิมพ์โรงเรียน: พร้อมพิมพ์ — {roomName}",
            ApplicationState.UnknownDevice => "เครื่องพิมพ์โรงเรียน: ต้องลงทะเบียน/ยืนยันห้อง",
            ApplicationState.IdentityUnresolved => "เครื่องพิมพ์โรงเรียน: บล็อก (คิว/ตัวตนขัดแย้ง)",
            ApplicationState.MultipleDevicesBlocked => "เครื่องพิมพ์โรงเรียน: บล็อก (เสียบมากกว่า 1 เครื่อง)",
            ApplicationState.SwitchFailed => "เครื่องพิมพ์โรงเรียน: ผิดพลาด (สลับไม่สำเร็จ)",
            ApplicationState.Paused => "เครื่องพิมพ์โรงเรียน: หยุดชั่วคราว",
            _ => "School Printer Auto Switch"
        };

        return raw.Length <= 63 ? raw : raw[..60] + "...";
    }

    public string GetLocalizedPolicyText(LegacyDefaultPrinterPolicyState state, string fallbackEnglish)
    {
        if (!IsThai)
        {
            return fallbackEnglish;
        }

        return state switch
        {
            LegacyDefaultPrinterPolicyState.UserManagedDefault_1 =>
                "นโยบาย Windows ปกติ (1): ปิดโหมด 'Let Windows manage my default printer' แล้ว",
            LegacyDefaultPrinterPolicyState.WindowsManagedDefaultEnabled_0 =>
                "คำเตือน (0): Windows เปิดโหมด 'Let Windows manage my default printer' อยู่ Windows อาจเปลี่ยนเครื่องพิมพ์หลักเองเมื่อสั่งพิมพ์เป็น PDF หรือคิวอื่น",
            LegacyDefaultPrinterPolicyState.MissingRegistryValueRequiresValidation =>
                "ไม่พบค่า Registry (ต้องตรวจสอบ): กรุณาตรวจใน Windows Settings -> Printers & scanners ว่าปิด 'Let Windows manage my default printer' แล้ว",
            _ => "สถานะนโยบาย Windows: กำลังตรวจสอบ / ไม่ทราบค่า"
        };
    }

    public (string Title, string Body) GetTrayBalloonText(CoordinatorStatusSnapshot snapshot)
    {
        if (!IsThai)
        {
            return snapshot.State switch
            {
                ApplicationState.Active => (
                    $"Ready to Print — {snapshot.RegisteredRoomName}",
                    $"Default printer switched to '{snapshot.ResolvedQueueName}'. If a Print dialog was already open, reopen it before printing."),
                ApplicationState.MultipleDevicesBlocked => (
                    "Blocked — Multiple Canon G2010 Printers Connected",
                    snapshot.DetailMessage),
                ApplicationState.UnknownDevice => (
                    "Action Needed — Printer Room Registration",
                    snapshot.DetailMessage),
                _ => (snapshot.UiStatusLabel, snapshot.DetailMessage)
            };
        }

        return snapshot.State switch
        {
            ApplicationState.Active => (
                $"พร้อมสั่งพิมพ์ — {snapshot.RegisteredRoomName}",
                $"สลับเครื่องพิมพ์หลักเป็น '{snapshot.ResolvedQueueName}' แล้ว หากเปิดหน้าต่าง Print ค้างไว้กรุณาปิดแล้วเปิดใหม่ก่อนพิมพ์"),
            ApplicationState.MultipleDevicesBlocked => (
                "บล็อกการทำงาน — เสียบเครื่องพิมพ์ Canon G2010 มากกว่า 1 เครื่อง",
                "ตรวจพบเครื่องพิมพ์ Canon PIXMA G2010 เชื่อมต่อพร้อมกันมากกว่า 1 เครื่อง กรุณาถอดให้เหลือเพียง 1 เครื่อง"),
            ApplicationState.UnknownDevice => (
                "ต้องดำเนินการ — ลงทะเบียนห้องเรียน",
                $"ตรวจพบเครื่องพิมพ์ซีเรียล {snapshot.ConnectedUsbSerial ?? "-"} กรุณาเปิดหน้าต่างโปรแกรมเพื่อลงทะเบียนหรือยืนยันห้อง"),
            _ => (
                GetLocalizedStatusLabel(snapshot.State, snapshot.RegisteredRoomName, snapshot.ResolvedQueueName),
                snapshot.DetailMessage)
        };
    }

    private AppLanguage TryLoadSavedLanguage(AppLanguage fallback)
    {
        try
        {
            if (!File.Exists(_settingsFilePath))
            {
                return fallback;
            }

            string json = File.ReadAllText(_settingsFilePath, Encoding.UTF8);
            var doc = JsonSerializer.Deserialize<UiSettingsDocument>(json);
            if (doc is not null && Enum.IsDefined(typeof(AppLanguage), doc.Language))
            {
                return doc.Language;
            }
        }
        catch
        {
        }

        return fallback;
    }

    private void TrySaveLanguage(AppLanguage language)
    {
        try
        {
            string? dir = Path.GetDirectoryName(_settingsFilePath);
            if (!string.IsNullOrWhiteSpace(dir))
            {
                Directory.CreateDirectory(dir);
            }

            string json = JsonSerializer.Serialize(new UiSettingsDocument(language), new JsonSerializerOptions { WriteIndented = true });
            File.WriteAllText(_settingsFilePath, json, Encoding.UTF8);
        }
        catch
        {
            // Non-fatal: language preference persistence must never crash the app
        }
    }
}

