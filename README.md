# BAPSM-Plus

ระบบจัดการสต็อก ASP.NET Core MVC บน .NET 10 ใช้ Microsoft SQL Server และใช้ Python สำหรับ Smart Stock Forecast โปรเจกต์เว็บอยู่ใน `BAPStockManagement/`

## เริ่มต้นบนเครื่องนักพัฒนา

ติดตั้ง .NET 10 SDK, SQL Server สำหรับพัฒนา และ Python 3.13 หากต้องการใช้ Forecast ใช้ฐานข้อมูลและบัญชีทดสอบแยกจาก Production

จาก Root Repository ให้คัดลอกไฟล์ตัวอย่างถ้าต้องการใช้ไฟล์ `.env`

```powershell
Copy-Item .env.example BAPStockManagement/.env
```

ใส่ Connection String ของฐานข้อมูลสำหรับพัฒนาใน `BAPStockManagement/.env` ที่คีย์ `ConnectionStrings__DefaultConnection` ตัวอย่างสำหรับ SQL Server LocalDB บน Windows คือ `Server=(localdb)\MSSQLLocalDB;Database=BAPSM_Dev;Integrated Security=True;Encrypt=True;TrustServerCertificate=True` ใช้ `TrustServerCertificate=True` เฉพาะเครื่องพัฒนาเท่านั้น ฐานข้อมูล Azure ควรใช้ใบรับรองที่ตรวจสอบได้

แอปจะอ่าน `.env` จากโฟลเดอร์โปรเจกต์เมื่อ Environment เป็น `Development` รองรับ `KEY=VALUE` หนึ่งรายการต่อบรรทัด ใส่เครื่องหมายคำพูดคู่ครอบค่าได้ และใช้ `#` เปิดบรรทัดสำหรับหมายเหตุ ค่าใน `.env` มีลำดับสูงกว่า `appsettings*.json` แต่ต่ำกว่า User Secrets, environment variables และอาร์กิวเมนต์ตามลำดับ Git จะละเว้นไฟล์นี้ และ build กับ publish จะไม่คัดลอกไปใน output

อีกทางหนึ่งคือใช้ .NET User Secrets หรือ environment variables ใน PowerShell ของเครื่องพัฒนา

```powershell
dotnet user-secrets set "ConnectionStrings:DefaultConnection" "<LOCAL_SQL_SERVER_CONNECTION_STRING>" --project BAPStockManagement/BAPStockManagement.csproj
# หรือกำหนดให้กับ PowerShell session ปัจจุบัน
$env:ConnectionStrings__DefaultConnection = '<LOCAL_SQL_SERVER_CONNECTION_STRING>'
```

| Environment variable | การใช้งาน |
| --- | --- |
| `ConnectionStrings__DefaultConnection` | Connection String ของ SQL Server |
| `ConnectionStrings__DefaultConnectionPassword` | รหัสผ่านแยกสำหรับ SQL Authentication หากตั้งไว้ แอปจะใช้ค่านี้แทนรหัสผ่านใน Connection String |
| `Database__RunStartupSeeders` | ค่าเริ่มต้นคือ `false` เปิดเฉพาะเมื่อจำเป็นต้องเตรียมฐานข้อมูลสำหรับพัฒนา เพราะ seeders สามารถเขียนข้อมูลได้ |
| `SeedSuperAdmin__Email`, `SeedSuperAdmin__Password` | บัญชีเริ่มต้นเมื่อเปิด seeders และยังไม่มีผู้ใช้ ควรเก็บใน User Secrets หรือ environment variables |
| `SmartStockForecast__PythonExecutable` | พาธเต็มของ Python ที่ติดตั้งแพ็กเกจ Forecast แล้ว |
| `SmartStockForecast__TimeoutSeconds` | เวลารอ worker ค่าเริ่มต้น 120 วินาที |

เตรียม schema จากฐานข้อมูลพัฒนาที่ผ่านการอนุมัติหรือสำเนาที่ลบข้อมูลจริงแล้ว โฟลเดอร์ `Migrations/` มี migration ที่ต่อยอดจาก schema เดิม หากเริ่มจากฐานข้อมูลว่าง ให้เตรียม baseline ก่อนใช้ migration เมื่อฐานข้อมูลพร้อมแล้ว ให้รันคำสั่งจาก Root Repository

```powershell
dotnet restore BAPStockManagement/BAPStockManagement.csproj
dotnet build BAPStockManagement/BAPStockManagement.csproj --no-restore
dotnet run --project BAPStockManagement/BAPStockManagement.csproj --launch-profile https
```

เปิด `https://localhost:7132/Account/Login` และใช้บัญชีทดสอบของฐานข้อมูลพัฒนา หากยังไม่มีใบรับรอง HTTPS สำหรับพัฒนา ให้ใช้ `dotnet dev-certs https --trust`

## AI Forecasting

จาก Root Repository ให้สร้าง Python environment และติดตั้งแพ็กเกจตามเวอร์ชันที่โมเดลกำหนด

```powershell
py -3.13 -m venv .venv
.\.venv\Scripts\python.exe -m pip install -r BAPStockManagement/Forecasting/requirements.txt
$env:SmartStockForecast__PythonExecutable = (Resolve-Path .\.venv\Scripts\python.exe).Path
```

เปิด Smart Stock Dashboard ด้วยบัญชีทดสอบ ฐานข้อมูลต้องมีประวัติยอดขายรายสัปดาห์เพียงพอสำหรับกลุ่มสินค้า โดย worker ต้องการข้อมูลอย่างน้อย 52 สัปดาห์ เก็บสคริปต์ ไฟล์ตั้งค่า และโมเดลใน `BAPStockManagement/Forecasting/` ซึ่งจะถูกคัดลอกไปทั้ง build และ publish ดูรายละเอียดการทำงานใน [คู่มือ Forecasting](BAPStockManagement/Forecasting/README.md)

## Azure App Service และ GitHub Actions

ก่อนนำเวอร์ชันนี้ขึ้น Production ให้ผู้ดูแลตรวจ App Service ว่ามี Connection String ชื่อ `DefaultConnection` ในส่วน Connection strings (ชนิด SQLAzure หรือ SQLServer ตามการตั้งค่าเดิม) หรือ App setting ชื่อ `ConnectionStrings__DefaultConnection` หากแยกรหัสผ่านออกจาก Connection String ให้เพิ่ม App setting `ConnectionStrings__DefaultConnectionPassword` เก็บค่าใน App Service หรืออ้างอิง Azure Key Vault เก็บ `Database__RunStartupSeeders` เป็น `false` สำหรับการรันปกติ และชี้ `SmartStockForecast__PythonExecutable` ไปยัง Python บน App Service ที่มีแพ็กเกจตาม `requirements.txt`

รหัสผ่าน SQL ที่เคยอยู่ใน Git history และไฟล์ deploy ต้องเปลี่ยนโดยผู้ดูแลระบบ อัปเดตค่าที่ App Service ใช้และยืนยันการเชื่อมต่อหลังเปลี่ยน การนำไฟล์ออกจาก Git tracking มีผลกับ commit ถัดไป ส่วน commit เก่ายังคงมีสำเนาเดิม

Workflow [main_bapsm-plus.yml](.github/workflows/main_bapsm-plus.yml) ใช้ .NET 10 บน Windows เพื่อ build และ publish จาก `BAPStockManagement/` จากนั้นตรวจไฟล์ที่ Forecast ต้องใช้และส่งเฉพาะ publish artifact ให้ deploy job เดิม Workflow จะทำงานเมื่อ push ไปที่ `main` หรือสั่งรันด้วยตนเอง การทดสอบ publish ในเครื่องทำได้จาก Root Repository

```powershell
dotnet build BAPStockManagement/BAPStockManagement.csproj --configuration Release
dotnet publish BAPStockManagement/BAPStockManagement.csproj --configuration Release --no-build --output publish
```

ไฟล์ใน `bin/`, `obj/`, `publish/` และ `deploy.zip` เป็นผลลัพธ์ที่สร้างใหม่ได้ Workflow สร้างโฟลเดอร์ publish ของตัวเองและอัปโหลดเป็น artifact
