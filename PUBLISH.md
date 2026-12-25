# نشر تحديث Egypt.Player من موقعك (alagmy.com/Egyptplayer)

## مرة واحدة بس على جهازك
1. سطّب **.NET 10 SDK**: https://dotnet.microsoft.com/download/dotnet/10.0
2. سطّب **Inno Setup**: https://jrsoftware.org/isdl.php
3. شغّل `1-create-update-key.bat` واختار باسورد (10 حروف أو أكتر) واكتبه في ورقة.
   - بيتعمل ملف `EgyptPlayer-KEY-BACKUP.pem` على سطح المكتب: انقله على فلاشة + Google Drive وامسحه من سطح المكتب.
   - المفتاح الأصلي بيتحفظ مشفّر بويندوز، وبيفتح بس على جهازك ومن حسابك.

## كل ما تعمل إصدار جديد
1. غيّر رقم الإصدار في `src/EgyptPlayer/EgyptPlayer.csproj` (`<Version>1.2.0</Version>`).
2. اكتب الجديد في `CHANGELOG.md` تحت عنوان `## 1.2.0` (ده اللي المستخدمين هيشوفوه).
3. شغّل `3-publish-update.bat` واستنى لحد ما فولدر `upload` يفتح.
4. ارفع **كل** اللي في فولدر `upload` على الاستضافة في `public_html/Egyptplayer`
   (ارفع ملف الـ exe الأول، وبعده `update.json` في الآخر).

## لو غيّرت الجهاز
شغّل `2-restore-key.bat` واسحب عليه ملف `EgyptPlayer-KEY-BACKUP.pem` واكتب الباسورد.

## الأمان
- ملف `update.json` موقّع بمفتاحك الخاص. البرنامج المتسطّب عند الناس بيرفض أي تحديث مش موقّع بيه،
  أو اتغيّر فيه بايت واحد، أو إصداره أقدم من اللي عنده.
- عشان كده حتى لو حد اخترق الاستضافة مش هيقدر يبعت للناس برنامج مضروب.
- ماترفعش ملف `.pem` ولا فولدر `%AppData%\EgyptPlayer-Release` على أي موقع أبدًا.
