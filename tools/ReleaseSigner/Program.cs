// Egypt.Player release tool
//   keygen  <repo>            create the update key (once), write the public key into the player's code
//   restore <repo> <backup>   put the key from the backup file on a new PC
//   sign    <repo>            sign dist\EgyptPlayer-Setup-x.y.z.exe and prepare the "upload" folder
//
// The private key is stored encrypted with Windows DPAPI: it only opens for this Windows user on this PC.
// A password-protected backup is written once, for when the PC is replaced.

using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

[assembly: System.Runtime.Versioning.SupportedOSPlatform("windows")]

static class Program
{
    static readonly string KeyDir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "EgyptPlayer-Release");
    static readonly string KeyFile = Path.Combine(KeyDir, "update-key.bin");
    static readonly byte[] Entropy = Encoding.UTF8.GetBytes("Egypt.Player update signing key v1");

    static int Main(string[] args)
    {
        Console.OutputEncoding = Encoding.UTF8;
        try
        {
            if (args.Length >= 2 && args[0] == "keygen") return KeyGen(args[1]);
            if (args.Length >= 3 && args[0] == "restore") return Restore(args[1], args[2]);
            if (args.Length >= 2 && args[0] == "sign") return Sign(args[1]);
            if (args.Length >= 2 && args[0] == "prepare") return Prepare(args[1]);
            if (args.Length >= 5 && args[0] == "page")      // page <version> <setupName> <size> <out.html>
            {
                File.WriteAllText(args[4], DownloadPage(args[1], args[2], "", long.Parse(args[3])), new UTF8Encoding(false));
                return 0;
            }
            Console.WriteLine("usage: keygen <repo> | restore <repo> <backup.pem> | sign <repo>");
            return 2;
        }
        catch (Exception ex)
        {
            Error(ex.Message);
            return 1;
        }
    }

    // ------------------------------------------------------------------ keygen
    static int KeyGen(string repo)
    {
        if (File.Exists(KeyFile))
        {
            Error("Key already exists on this PC  /  المفتاح موجود بالفعل على الجهاز ده — مش محتاج تعمله تاني.");
            return 1;
        }
        var keysNow = ReadKeys(repo);
        if (keysNow.Count > 0)
        {
            Error("The player already has a key. On a new PC use 2-restore-key.bat with your backup file.\n" +
                  "البرنامج فيه مفتاح بالفعل. لو ده جهاز جديد استخدم 2-restore-key.bat مع ملف النسخة الاحتياطية.");
            return 1;
        }

        Console.WriteLine("Choose a backup password (at least 10 characters). WRITE IT DOWN — without it the backup is useless.");
        Console.WriteLine("اختار باسورد للنسخة الاحتياطية (10 حروف على الأقل). اكتبه في ورقة واحتفظ بيه.");
        var pw = AskPassword("Password / الباسورد: ");
        if (pw.Length < 10) { Error("Too short / قصير جدًا"); return 1; }
        if (AskPassword("Again / تاني: ") != pw) { Error("Passwords differ / الباسوردين مختلفين"); return 1; }

        using var ec = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        SaveLocal(ec);

        var desktop = Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory);
        var backup = Path.Combine(desktop, "EgyptPlayer-KEY-BACKUP.pem");
        var pbe = new PbeParameters(PbeEncryptionAlgorithm.Aes256Cbc, HashAlgorithmName.SHA256, 600_000);
        File.WriteAllText(backup, ec.ExportEncryptedPkcs8PrivateKeyPem(pw, pbe));

        var pub = Convert.ToBase64String(ec.ExportSubjectPublicKeyInfo());
        WriteKeys(repo, new List<string> { pub });

        Ok("Key created. / المفتاح اتعمل.");
        Console.WriteLine();
        Console.WriteLine("Backup file / ملف النسخة الاحتياطية:  " + backup);
        Console.WriteLine("انقله على فلاشة + Google Drive وامسحه من سطح المكتب. من غيره لو الجهاز باظ مش هتقدر تنزّل تحديثات تاني.");
        return 0;
    }

    // ------------------------------------------------------------------ restore
    static int Restore(string repo, string backup)
    {
        var pem = File.ReadAllText(backup.Trim('"'));
        var pw = AskPassword("Backup password / باسورد النسخة الاحتياطية: ");
        using var ec = ECDsa.Create();
        try { ec.ImportFromEncryptedPem(pem, pw); }
        catch (CryptographicException) { Error("Wrong password or damaged file / الباسورد غلط أو الملف بايظ"); return 1; }
        var pub = Convert.ToBase64String(ec.ExportSubjectPublicKeyInfo());
        var keys = ReadKeys(repo);
        if (keys.Count == 0)
        {
            // fresh copy of the code on a new PC: put the lock (public key) back into the player
            WriteKeys(repo, new List<string> { pub });
        }
        else if (!keys.Contains(pub))
        {
            Error("This backup does not match the key inside the player. / النسخة دي مش بتاعة مفتاح البرنامج.");
            return 1;
        }
        if (File.Exists(KeyFile))
        {
            using (var cur = LoadLocal())
                if (Convert.ToBase64String(cur.ExportSubjectPublicKeyInfo()) == pub) { Ok("This PC already has this key. / الجهاز ده عليه نفس المفتاح بالفعل."); return 0; }
            Console.WriteLine("This PC has a DIFFERENT key. Replace it with the key from the backup? Type YES:");
            Console.WriteLine("الجهاز ده عليه مفتاح تاني مختلف. عاوز تستبدله بالمفتاح اللي في النسخة الاحتياطية؟ اكتب YES:");
            if ((Console.ReadLine() ?? "").Trim() != "YES") { Error("Nothing changed. / ماتغيّرش حاجة."); return 1; }
            var keep = Path.Combine(KeyDir, $"update-key.replaced-{DateTime.Now:yyyyMMdd-HHmmss}.bin");
            File.Copy(KeyFile, keep);   // the old key stays on this PC, just set aside
        }
        SaveLocal(ec);
        Ok("Key restored on this PC. / المفتاح اترجع على الجهاز ده.");
        return 0;
    }

    // ------------------------------------------------------------------ prepare
    // Runs before every build: makes sure the player's code carries the lock (public key) of the key on this PC.
    static int Prepare(string repo)
    {
        if (!File.Exists(KeyFile))
        {
            Error("No key on this PC. Run 1-create-update-key.bat (first time) or 2-restore-key.bat (backup).\n" +
                  "مفيش مفتاح على الجهاز ده. شغّل 1-create-update-key.bat أو 2-restore-key.bat الأول.");
            return 1;
        }
        using var ec = LoadLocal();
        var pub = Convert.ToBase64String(ec.ExportSubjectPublicKeyInfo());
        var keys = ReadKeys(repo);
        if (keys.Contains(pub)) { Ok("Update key OK / مفتاح التحديث تمام"); return 0; }
        // keep any older lock that is already there (old installs can still check), add this PC's lock first
        keys.Insert(0, pub);
        WriteKeys(repo, keys);
        Ok("Update key added to the player / مفتاح التحديث اتحط في البرنامج");
        return 0;
    }

    // ------------------------------------------------------------------ sign
    static int Sign(string repo)
    {
        if (!File.Exists(KeyFile)) { Error("No key on this PC. Run 1-create-update-key.bat (first time) or 2-restore-key.bat. / مفيش مفتاح على الجهاز ده."); return 1; }
        using var ec = LoadLocal();
        var pub = Convert.ToBase64String(ec.ExportSubjectPublicKeyInfo());

        var csproj = File.ReadAllText(Path.Combine(repo, "src", "EgyptPlayer", "EgyptPlayer.csproj"));
        var version = Regex.Match(csproj, @"<Version>\s*([0-9]+\.[0-9]+\.[0-9]+)\s*</Version>").Groups[1].Value;
        if (version.Length == 0) throw new InvalidDataException("Version not found in EgyptPlayer.csproj");

        // 0) users must be able to trust this key: the latest published update.json must be signed with it
        if (!SameKeyAsPublished(csproj, pub)) return 1;

        // 1) the built player must contain this key, or installed copies could never check later updates
        var dll = Path.Combine(repo, "publish", "EgyptPlayer.dll");
        if (!File.Exists(dll)) throw new FileNotFoundException("publish\\EgyptPlayer.dll not found — build first.");
        var dllBytes = File.ReadAllBytes(dll);
        if (IndexOf(dllBytes, Encoding.Unicode.GetBytes(pub)) < 0)
            throw new InvalidDataException("The built player does not contain your update key. Build again after creating the key.\nالنسخة المبنية مافيهاش مفتاحك — اعمل build تاني.");

        // 2) the installer
        var setupName = $"EgyptPlayer-Setup-{version}.exe";
        var setup = Path.Combine(repo, "dist", setupName);
        if (!File.Exists(setup)) throw new FileNotFoundException("dist\\" + setupName + " not found.");
        var setupBytes = File.ReadAllBytes(setup);
        if (setupBytes.Length < 2 || setupBytes[0] != 'M' || setupBytes[1] != 'Z') throw new InvalidDataException("Installer is not a Windows program.");
        var sha = Convert.ToHexString(SHA256.HashData(setupBytes)).ToLowerInvariant();

        // 3) notes = the section of CHANGELOG.md for this version
        var notes = ReadNotes(Path.Combine(repo, "CHANGELOG.md"), version);

        var payload = JsonSerializer.SerializeToUtf8Bytes(new
        {
            app = "EgyptPlayer",
            version,
            date = DateTime.UtcNow.ToString("yyyy-MM-ddTHH:mm:ssZ"),
            setup = setupName,
            size = setupBytes.LongLength,
            sha256 = sha,
            notes,
        }, new JsonSerializerOptions { Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping });
        var sig = ec.SignData(payload, HashAlgorithmName.SHA256, DSASignatureFormat.IeeeP1363FixedFieldConcatenation);

        // self-check exactly like the player does
        using (var check = ECDsa.Create())
        {
            check.ImportSubjectPublicKeyInfo(Convert.FromBase64String(pub), out _);
            if (!check.VerifyData(payload, sig, HashAlgorithmName.SHA256, DSASignatureFormat.IeeeP1363FixedFieldConcatenation))
                throw new CryptographicException("Signature self-check failed.");
        }

        var outDir = Path.Combine(repo, "upload");
        if (Directory.Exists(outDir)) Directory.Delete(outDir, true);
        Directory.CreateDirectory(outDir);
        File.Copy(setup, Path.Combine(outDir, setupName));
        File.WriteAllText(Path.Combine(outDir, "update.json"), JsonSerializer.Serialize(new
        {
            payload = Convert.ToBase64String(payload),
            signature = Convert.ToBase64String(sig),
        }, new JsonSerializerOptions { WriteIndented = true }));
        File.WriteAllText(Path.Combine(outDir, "index.html"), DownloadPage(version, setupName, notes, setupBytes.LongLength), new UTF8Encoding(false));
        File.WriteAllText(Path.Combine(outDir, ".htaccess"), Htaccess, new UTF8Encoding(false));

        Ok($"Version {version} signed. Upload everything in the \"upload\" folder to public_html/Egyptplayer");
        Console.WriteLine($"النسخة {version} اتوقّعت. ارفع كل اللي في فولدر upload على public_html/Egyptplayer");
        return 0;
    }

    /// <summary>
    /// Stops a release signed with a different key than the one installed copies know (e.g. a second PC
    /// with its own key): their update check would reject it as "not signed".
    /// </summary>
    static bool SameKeyAsPublished(string csproj, string pub)
    {
        var slug = Regex.Match(csproj, @"<UpdateRepo[^>]*>\s*([^<\s]+)\s*</UpdateRepo>").Groups[1].Value;
        if (slug.Length == 0) return true;
        string json;
        try
        {
            using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(20) };
            http.DefaultRequestHeaders.UserAgent.ParseAdd("EgyptPlayer-ReleaseSigner");
            using var resp = http.GetAsync($"https://github.com/{slug}/releases/latest/download/update.json").GetAwaiter().GetResult();
            if (resp.StatusCode == System.Net.HttpStatusCode.NotFound) return true;      // nothing published yet
            resp.EnsureSuccessStatusCode();
            json = resp.Content.ReadAsStringAsync().GetAwaiter().GetResult();
        }
        catch (Exception ex)
        {
            Console.WriteLine("Could not check GitHub (" + ex.Message + ") — continuing. / ماقدرتش أتأكد من GitHub — هكمّل.");
            return true;
        }
        try
        {
            using var doc = JsonDocument.Parse(json);
            var payload = Convert.FromBase64String(doc.RootElement.GetProperty("payload").GetString() ?? "");
            var sig = Convert.FromBase64String(doc.RootElement.GetProperty("signature").GetString() ?? "");
            using var check = ECDsa.Create();
            check.ImportSubjectPublicKeyInfo(Convert.FromBase64String(pub), out _);
            if (check.VerifyData(payload, sig, HashAlgorithmName.SHA256, DSASignatureFormat.IeeeP1363FixedFieldConcatenation)) return true;
        }
        catch (Exception) { }
        Error("STOP: the key on this PC is NOT the key your users' copies know. They would get \"update not signed\".\n" +
              "Publish from the PC that has the right key, or run 2-restore-key.bat here with that key's backup (.pem).\n" +
              "وقّف: المفتاح اللي على الجهاز ده مش هو المفتاح اللي البرنامج عند الناس بيعرفه، والتحديث هيترفض عندهم.\n" +
              "انشر من الجهاز اللي عليه المفتاح الصح، أو شغّل 2-restore-key.bat هنا بملف النسخة الاحتياطية بتاعه.");
        return false;
    }

    // ------------------------------------------------------------------ helpers
    static void SaveLocal(ECDsa ec)
    {
        Directory.CreateDirectory(KeyDir);
        var raw = ec.ExportPkcs8PrivateKey();
        var enc = ProtectedData.Protect(raw, Entropy, DataProtectionScope.CurrentUser);
        CryptographicOperations.ZeroMemory(raw);
        File.WriteAllBytes(KeyFile, enc);
    }

    static ECDsa LoadLocal()
    {
        var raw = ProtectedData.Unprotect(File.ReadAllBytes(KeyFile), Entropy, DataProtectionScope.CurrentUser);
        var ec = ECDsa.Create();
        ec.ImportPkcs8PrivateKey(raw, out _);
        CryptographicOperations.ZeroMemory(raw);
        return ec;
    }

    static string KeyCs(string repo) => Path.Combine(repo, "src", "EgyptPlayer", "Services", "UpdateKey.cs");

    static List<string> ReadKeys(string repo)
    {
        var s = File.ReadAllText(KeyCs(repo));
        var m = Regex.Match(s, @"PublicKeys\s*=\s*\{([^}]*)\}");
        return Regex.Matches(m.Groups[1].Value, "\"([A-Za-z0-9+/=]+)\"").Select(x => x.Groups[1].Value).ToList();
    }

    static void WriteKeys(string repo, List<string> keys)
    {
        var file = KeyCs(repo);
        var s = File.ReadAllText(file);
        var list = string.Join(", ", keys.Select(k => "\"" + k + "\""));
        s = Regex.Replace(s, @"PublicKeys\s*=\s*\{[^}]*\}", "PublicKeys = { " + list + " }");
        File.WriteAllText(file, s, new UTF8Encoding(false));
    }

    static string ReadNotes(string changelog, string version)
    {
        if (!File.Exists(changelog)) return "";
        var sb = new StringBuilder();
        bool inside = false;
        foreach (var line in File.ReadAllLines(changelog))
        {
            if (line.StartsWith("## ", StringComparison.Ordinal))
            {
                if (inside) break;
                var head = line.Substring(3).Trim();
                inside = head == version || head.StartsWith(version + " ", StringComparison.Ordinal);
                continue;
            }
            if (inside) sb.AppendLine(line.Replace("**", ""));
        }
        return sb.ToString().Trim();
    }

    static string AskPassword(string prompt)
    {
        Console.Write(prompt);
        var sb = new StringBuilder();
        while (true)
        {
            var k = Console.ReadKey(true);
            if (k.Key == ConsoleKey.Enter) break;
            if (k.Key == ConsoleKey.Backspace) { if (sb.Length > 0) { sb.Length--; Console.Write("\b \b"); } continue; }
            if (!char.IsControl(k.KeyChar)) { sb.Append(k.KeyChar); Console.Write('*'); }
        }
        Console.WriteLine();
        return sb.ToString();
    }

    static int IndexOf(byte[] hay, byte[] needle)
    {
        for (int i = 0; i <= hay.Length - needle.Length; i++)
        {
            int j = 0;
            while (j < needle.Length && hay[i + j] == needle[j]) j++;
            if (j == needle.Length) return i;
        }
        return -1;
    }

    static string Esc(string s) => System.Net.WebUtility.HtmlEncode(s ?? "");

    static readonly (string Icon, string Title, string Text)[] Features =
    {
        ("🎬", "بيشغّل كل حاجة", "فيديو وصوت بكل الصيغ تقريبًا: MP4, MKV, AVI, MOV, WEBM, MP3, FLAC, WAV, M4A وغيرهم — من أقل جودة لحد 4K و8K."),
        ("⚡", "سريع جدًا", "النافذة بتفتح في لحظة، والتشغيل بيبدأ على طول، وبيستخدم كارت الشاشة في فك الفيديو فالجهاز مابيسخنش ومابيهنجش."),
        ("⏯️", "بيكمّل من مكان ما وقفت", "اقفل الفيلم في أي وقت، ولما تفتحه تاني يكمّل من نفس الثانية."),
        ("📂", "قائمة تشغيل ذكية", "قرّب الماوس من اليمين تظهر كل الملفات اللي في نفس الفولدر، مع تشغيل عشوائي وتكرار."),
        ("💬", "ترجمة بضغطة واحدة", "دوّر على ترجمة عربي أو أي لغة للفيلم من أكتر من موقع ترجمات، وتشتغل على طول."),
        ("🎵", "للأغاني كمان", "Spectrum وMilkDrop بيتحركوا مع الموسيقى، وصورة الألبوم، ومشغّل مصغّر بيفضل فوق كل النوافذ."),
        ("🖼️", "عارض صور", "افتح الصور وشغّلها عرض تلقائي (Slideshow) بالسرعة اللي تحبها."),
        ("📸", "لقطة وتسجيل مقطع", "خد صورة من الفيديو أو سجّل جزء منه بضغطة، واحفظه في أي مكان."),
        ("🖥️", "ملء الشاشة بدبل كليك", "دبل كليك يكبّر ويصغّر، والبرنامج ممكن يفضل فوق كل النوافذ وانت بتتفرج."),
        ("🎮", "تحكم كامل", "كل زراير الماوس والكيبورد تقدر تغيّرها زي ما تحب، زي المشغلات المشهورة."),
        ("🎨", "شكل يعجبك", "أسود أنيق افتراضيًا، و9 سكنات وألوان تختار منها، وبثلاث لغات: عربي وEnglish وFrançais."),
        ("🔒", "آمن ومحدّث دايمًا", "بيحدّث نفسه لوحده، وكل تحديث موقّع إلكترونيًا فمحدش يقدر يزوّر نسخة باسمه. ومن غير إعلانات."),
    };

    static string DownloadPage(string version, string setupName, string notes, long size)
    {
        var cards = string.Join("\n", Features.Select(f =>
            $"<div class=\"card\"><div class=\"ic\">{f.Icon}</div><h3>{Esc(f.Title)}</h3><p>{Esc(f.Text)}</p></div>"));
        var href = Uri.EscapeDataString(setupName);
        return $@"<!DOCTYPE html>
<html lang=""ar"" dir=""rtl"">
<head>
<meta charset=""utf-8"">
<meta name=""viewport"" content=""width=device-width, initial-scale=1"">
<title>Egypt.Player — مشغل الفيديو والصوت</title>
<meta name=""description"" content=""Egypt.Player مشغل فيديو وصوت وصور سريع لويندوز: كل الصيغ، يكمّل من مكان ما وقفت، ترجمة بضغطة، وتحديث تلقائي."">
<style>
*{{box-sizing:border-box}}
body{{margin:0;font-family:""Segoe UI"",Tahoma,sans-serif;background:#0b0b0d;color:#eee}}
.hero{{text-align:center;padding:64px 20px 40px;background:radial-gradient(ellipse at top,#2a2110 0%,#0b0b0d 70%)}}
h1{{font-size:56px;margin:0;color:#e8b44a;letter-spacing:1px}}
.tag{{font-size:22px;margin:12px 0 0;color:#ddd}}
.btn{{display:inline-block;margin:32px 0 12px;padding:18px 44px;background:#e8b44a;color:#111;border-radius:12px;font-size:22px;font-weight:700;text-decoration:none;box-shadow:0 8px 30px rgba(232,180,74,.25)}}
.btn:hover{{background:#f3c25a}}
.meta{{color:#999;font-size:14px}}
.grid{{max-width:1080px;margin:0 auto;padding:20px;display:grid;grid-template-columns:repeat(auto-fill,minmax(300px,1fr));gap:18px}}
.card{{background:#151518;border:1px solid #26262b;border-radius:14px;padding:22px}}
.ic{{font-size:30px}}
.card h3{{margin:10px 0 6px;color:#e8b44a;font-size:19px}}
.card p{{margin:0;color:#c9c9cf;line-height:1.7;font-size:15px}}
footer{{text-align:center;color:#888;font-size:14px;padding:36px 20px 48px;line-height:2}}
a{{color:#e8b44a}}
</style>
</head>
<body>
<div class=""hero"">
<h1>Egypt.Player</h1>
<p class=""tag"">مشغل فيديو وصوت وصور سريع وقوي لويندوز</p>
<a class=""btn"" href=""{href}"">تحميل البرنامج</a>
<div class=""meta"">الإصدار {Esc(version)} — {size / 1048576.0:0.0} MB — ويندوز 10 و 11 (64 بت)</div>
</div>
<div class=""grid"">
{cards}
</div>
<footer>
<a class=""btn"" style=""margin:0 0 18px;font-size:18px;padding:14px 34px"" href=""{href}"">تحميل Egypt.Player</a><br>
للتواصل والدعم: <a href=""mailto:engatoo@gmail.com"">engatoo@gmail.com</a> — <a href=""https://wa.me/201018111057"">01018111057</a> (واتساب)<br>
تم البناء بمساعده م.أسامه الدسوقي المنصوره
</footer>
</body></html>
";
    }

    const string Htaccess = @"# Egypt.Player update folder
<IfModule mod_headers.c>
  <Files ""update.json"">
    Header set Cache-Control ""no-cache, no-store, must-revalidate""
  </Files>
</IfModule>
AddType application/json .json
AddType application/octet-stream .exe
";

    static void Ok(string m) { Console.ForegroundColor = ConsoleColor.Green; Console.WriteLine(m); Console.ResetColor(); }
    static void Error(string m) { Console.ForegroundColor = ConsoleColor.Red; Console.WriteLine(m); Console.ResetColor(); }
}
