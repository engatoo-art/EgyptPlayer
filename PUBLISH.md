# نشر تحديث Egypt.Player

البرنامج بيدوّر على التحديث في **GitHub الأول**، ولو مش متاح بيدوّر على **alagmy.com/Egyptplayer**.

## على جهاز جديد (مرة واحدة)
1. سطّب .NET 10 SDK:  `winget install Microsoft.DotNet.SDK.10`
2. سطّب Inno Setup:   `winget install -e --id JRSoftware.InnoSetup`
3. اقفل شبابيك cmd.
4. شغّل `2-restore-key.bat` واسحب عليه ملف `EgyptPlayer-KEY-BACKUP.pem` واكتب الباسورد.
   (لو ملف الـ pem ضاع خالص: شغّل `1-create-update-key.bat` بدلها — بس اللي عندهم 1.2.0 هيحتاجوا يسطّبوا من جديد بإيديهم.)

## كل إصدار جديد
1. غيّر `<Version>` في `src/EgyptPlayer/EgyptPlayer.csproj`، واكتب الجديد في `CHANGELOG.md` تحت `## الرقم`.
2. شغّل `3-publish-update.bat` واستنى فولدر `upload`.
3. **GitHub (الأساسي):** https://github.com/engatoo-art/EgyptPlayer/releases/new
   - Tag: `vالرقم` (مثلًا `v2.0.0`) — العنوان — الوصف من CHANGELOG.
   - ارفع `EgyptPlayer-Setup-الرقم.exe` و `update.json` من فولدر `upload` ← Publish release.
4. **الموقع (احتياطي):** cPanel ← public_html/Egyptplayer ← ارفع الـ 4 ملفات اللي في `upload` (الـ exe الأول و update.json في الآخر).

## الأمان
- ماترفعش ملف `.pem` ولا فولدر الباسورد على أي مكان.
- ملف `src/EgyptPlayer/Services/UpdateKey.cs` فيه "القفل" بس — عادي يترفع على GitHub.
