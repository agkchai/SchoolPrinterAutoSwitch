# SchoolPrinterAutoSwitch v2.0.0

ระบบจัดการและสลับเครื่องพิมพ์ **Canon PIXMA G2010** อัตโนมัติสำหรับโรงเรียน (Windows Desktop App — .NET 8 / WPF)

---

## ความสามารถหลัก (Features)

1. **สลับเครื่องพิมพ์อัตโนมัติ (ไม่ล็อกพอร์ต USB):**
   - ตรวจสอบตัวตนเครื่องพิมพ์จาก **Hardware USB Serial Number** จริงผ่าน Windows CfgMgr32 PnP และ Print Spooler
   - ย้ายเสียบสายที่พอร์ต USB ช่องไหนของเครื่องก็ได้ ระบบยังคงจำห้องเรียนและสลับ Default Printer ให้ถูกต้อง
   - ระบบ Fail-Closed ป้องกันการสลับผิดคิวเมื่อเครื่องพิมพ์ `WorkOffline` หรือเสียบเครื่องพิมพ์มากกว่า 1 เครื่องพร้อมกัน
2. **ทำงานเบื้องหลังอัตโนมัติ (Auto Start & System Tray):**
   - รองรับการเปิดทำงานอัตโนมัติพร้อม Windows (`--minimized`) และควบคุมผ่านไอคอนมุมขวาล่าง
3. **ระบบ Printer Server ในวง LAN (ครบทั้ง 2 รูปแบบ):**
   - **Windows Printer Sharing:** เปิด/ปิดแชร์คิวเครื่องพิมพ์ในวง LAN (`\\<IP>\<ShareName>`) จากหน้าโปรแกรม
   - **Built-in LAN Print Server:** รองรับ Raw TCP Port `9100` และหน้าเว็บสั่งพิมพ์ `http://<IP>:9180/` (พิมพ์รูปภาพ/ข้อความ/RAW จากเบราว์เซอร์ได้โดยไม่ต้องลงไดรเวอร์)
4. **เครือข่าย P2P และแชทภายในโรงเรียน (สไตล์ QQ Messenger):**
   - ค้นหาเครื่องคอมพิวเตอร์อื่นในวง LAN ที่ติดตั้งโปรแกรมเดียวกันอัตโนมัติ (UDP Port `9185`)
   - ส่งข้อความแจ้งขอพิมพ์งานด่วน / ตอบกลับ 1 คลิก พร้อม Popup แจ้งเตือนมุมขวาล่าง และส่งไฟล์สั่งพิมพ์ข้ามเครื่องได้ทันที
5. **ตรวจสอบเวอร์ชั่นและติดตั้งไดรเวอร์ Canon G2010:**
   - ตรวจสอบสถานะ/เวอร์ชั่นไดรเวอร์ในเครื่องอัตโนมัติ พร้อมแพ็คไฟล์ติดตั้ง `win-g2010-1_3-n_mcd.exe` ในตัวติดตั้ง

---

## การดาวน์โหลดและติดตั้ง (Download & Install)

1. ไปที่หน้า **[Releases](../../releases/latest)** แล้วดาวน์โหลดไฟล์ **`SchoolPrinterAutoSwitch-Setup-v2.0.0.exe`**
2. คลิกขวาที่ไฟล์แล้วเลือก **Run as administrator** (เพื่อให้ตัวติดตั้งตั้งค่า Windows Firewall สำหรับ P2P/Print Server อัตโนมัติ) จากนั้นกด `Next` → `Install`
3. สำหรับการติดตั้งอัตโนมัติบนหลายเครื่อง (Silent Auto-Install):
   ```powershell
   .\SchoolPrinterAutoSwitch-Setup-v2.0.0.exe /VERYSILENT /NORESTART
   ```

> **ความต้องการระบบ:** Windows 10 / Windows 11 (64-bit) และ .NET 8 Desktop Runtime (หรือใหม่กว่า)

---

## การคอมไพล์และทดสอบจากซอร์สโค้ด (Build & Test)

```powershell
# Build & Run 25 Automated Tests
dotnet build tests\SchoolPrinterAutoSwitch.Tests\SchoolPrinterAutoSwitch.Tests.csproj -c Release
.\tests\SchoolPrinterAutoSwitch.Tests\bin\Release\net8.0-windows\SchoolPrinterAutoSwitch.Tests.exe

# Publish
dotnet publish src\SchoolPrinterAutoSwitch\SchoolPrinterAutoSwitch.csproj -c Release -o publish
```
