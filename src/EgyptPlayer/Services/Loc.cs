using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Windows;

namespace EgyptPlayer.Services
{
    /// <summary>
    /// Simple runtime localization: Arabic / English / French.
    /// XAML: Text="{Binding [Key], Source={x:Static svc:Loc.Instance}}"
    /// </summary>
    public sealed class Loc : INotifyPropertyChanged
    {
        public static Loc Instance { get; } = new Loc();
        public event PropertyChangedEventHandler PropertyChanged;
        public event Action Changed;

        public string Lang { get; private set; } = "en";
        int Idx => Lang == "ar" ? 1 : Lang == "fr" ? 2 : 0;

        public string this[string key] => T.TryGetValue(key, out var v) ? v[Idx] : key;

        public FlowDirection FlowDirection => Lang == "ar" ? FlowDirection.RightToLeft : FlowDirection.LeftToRight;

        public void SetLanguage(string lang)
        {
            Lang = lang == "ar" || lang == "fr" ? lang : "en";
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs("Item[]"));
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(FlowDirection)));
            Changed?.Invoke();
        }

        public static string L(string key) => Instance[key];
        public static string F(string key, params object[] args) => string.Format(Instance[key], args);

        //                                       English, Arabic, French
        static readonly Dictionary<string, string[]> T = new Dictionary<string, string[]>
        {
            // ---------- Player ----------
            ["OpenFile"] = new[] { "Open file", "فتح ملف", "Ouvrir un fichier" },
            ["OpenFolder"] = new[] { "Open folder", "فتح مجلد", "Ouvrir un dossier" },
            ["OpenHint"] = new[] { "Drag & drop video or audio files here", "اسحب ملفات الفيديو أو الصوت وأفلتها هنا", "Glissez-déposez vos fichiers vidéo ou audio ici" },
            ["Play"] = new[] { "Play", "تشغيل", "Lecture" },
            ["Pause"] = new[] { "Pause", "إيقاف مؤقت", "Pause" },
            ["Stop"] = new[] { "Stop", "إيقاف", "Arrêt" },
            ["Previous"] = new[] { "Previous", "السابق", "Précédent" },
            ["Next"] = new[] { "Next", "التالي", "Suivant" },
            ["Mute"] = new[] { "Mute / unmute", "كتم / تشغيل الصوت", "Muet / son" },
            ["VolumeUp"] = new[] { "Volume up", "رفع الصوت", "Augmenter le volume" },
            ["VolumeDown"] = new[] { "Volume down", "خفض الصوت", "Baisser le volume" },
            ["Fullscreen"] = new[] { "Full screen", "ملء الشاشة", "Plein écran" },
            ["Playlist"] = new[] { "Playlist", "قائمة التشغيل", "Liste de lecture" },
            ["Settings"] = new[] { "Settings", "الإعدادات", "Paramètres" },
            ["AddFiles"] = new[] { "Add files", "إضافة ملفات", "Ajouter des fichiers" },
            ["AddFolder"] = new[] { "Add folder", "إضافة مجلد", "Ajouter un dossier" },
            ["Remove"] = new[] { "Remove selected", "حذف المحدد", "Supprimer la sélection" },
            ["Clear"] = new[] { "Clear playlist", "مسح القائمة", "Vider la liste" },
            ["SavePlaylist"] = new[] { "Save playlist", "حفظ القائمة", "Enregistrer la liste" },
            ["LoadPlaylist"] = new[] { "Open playlist", "فتح قائمة تشغيل", "Ouvrir une liste" },
            ["Pin"] = new[] { "Pin panel", "تثبيت القائمة", "Épingler le panneau" },
            ["Close"] = new[] { "Close", "إغلاق", "Fermer" },
            ["Items"] = new[] { "{0} items", "{0} ملف", "{0} éléments" },
            ["RepeatOff"] = new[] { "Repeat: off", "التكرار: متوقف", "Répétition : désactivée" },
            ["RepeatAll"] = new[] { "Repeat: all", "تكرار الكل", "Répéter tout" },
            ["RepeatOne"] = new[] { "Repeat: current file", "تكرار الملف الحالي", "Répéter le fichier" },
            ["ShuffleOn"] = new[] { "Shuffle: on", "التشغيل العشوائي: يعمل", "Aléatoire : activé" },
            ["ShuffleOff"] = new[] { "Shuffle: off", "التشغيل العشوائي: متوقف", "Aléatoire : désactivé" },
            ["VolumeOsd"] = new[] { "Volume {0}%", "الصوت {0}%", "Volume {0} %" },
            ["MutedOsd"] = new[] { "Muted", "تم كتم الصوت", "Muet" },
            ["UnmutedOsd"] = new[] { "Sound on", "تم تشغيل الصوت", "Son activé" },
            ["SpeedOsd"] = new[] { "Speed {0}x", "السرعة {0}x", "Vitesse {0}x" },
            ["ResumedFrom"] = new[] { "Resumed from {0}", "استكمال من {0}", "Reprise à {0}" },
            ["Speed"] = new[] { "Speed", "السرعة", "Vitesse" },
            ["Normal"] = new[] { "Normal", "عادي", "Normale" },
            ["AudioTrack"] = new[] { "Audio track", "مسار الصوت", "Piste audio" },
            ["Subtitles"] = new[] { "Subtitles", "الترجمة", "Sous-titres" },
            ["LoadSubtitle"] = new[] { "Load subtitle file…", "تحميل ملف ترجمة…", "Charger des sous-titres…" },
            ["AspectRatio"] = new[] { "Aspect ratio", "نسبة العرض", "Format d'image" },
            ["Default"] = new[] { "Default", "افتراضي", "Par défaut" },
            ["Screenshot"] = new[] { "Take screenshot", "التقاط صورة من الفيديو", "Capture d'écran" },
            ["ScreenshotSaved"] = new[] { "Screenshot saved", "تم حفظ الصورة", "Capture enregistrée" },
            ["Exit"] = new[] { "Exit", "خروج", "Quitter" },
            ["PlayError"] = new[] { "Cannot play: {0}", "تعذر تشغيل: {0}", "Lecture impossible : {0}" },
            ["ShowRemaining"] = new[] { "Click to switch elapsed / remaining time", "اضغط للتبديل بين الوقت المنقضي والمتبقي", "Cliquez pour basculer temps écoulé / restant" },
            ["MediaFiles"] = new[] { "Media files", "ملفات الوسائط", "Fichiers multimédias" },
            ["VideoFiles"] = new[] { "Video files", "ملفات الفيديو", "Fichiers vidéo" },
            ["AudioFiles"] = new[] { "Audio files", "ملفات الصوت", "Fichiers audio" },
            ["PlaylistFiles"] = new[] { "Playlists", "قوائم التشغيل", "Listes de lecture" },
            ["SubtitleFiles"] = new[] { "Subtitles", "ملفات الترجمة", "Sous-titres" },
            ["AllFiles"] = new[] { "All files", "كل الملفات", "Tous les fichiers" },

            // ---------- Settings ----------
            ["General"] = new[] { "General", "عام", "Général" },
            ["Appearance"] = new[] { "Appearance", "المظهر والألوان", "Apparence" },
            ["Keyboard"] = new[] { "Keyboard", "لوحة المفاتيح", "Clavier" },
            ["Mouse"] = new[] { "Mouse", "الماوس", "Souris" },
            ["FileAssoc"] = new[] { "File types", "أنواع الملفات", "Types de fichiers" },
            ["About"] = new[] { "About", "حول البرنامج", "À propos" },
            ["Language"] = new[] { "Interface language", "لغة الواجهة", "Langue de l'interface" },
            ["ResumePlayback"] = new[] { "Resume playback from where I stopped", "استكمال التشغيل من آخر نقطة توقفت عندها", "Reprendre la lecture là où je me suis arrêté" },
            ["AutoFolderPlaylist"] = new[] { "Add the other files in the same folder to the playlist", "إضافة باقي ملفات نفس المجلد إلى قائمة التشغيل تلقائيًا", "Ajouter les autres fichiers du même dossier à la liste" },
            ["SingleInstance"] = new[] { "Open new files in the same window", "فتح الملفات الجديدة في نفس النافذة", "Ouvrir les nouveaux fichiers dans la même fenêtre" },
            ["HardwareDecoding"] = new[] { "Hardware acceleration (GPU decoding)", "التسريع عبر كارت الشاشة (GPU)", "Accélération matérielle (décodage GPU)" },
            ["RememberVolume"] = new[] { "Remember volume level", "تذكر مستوى الصوت", "Mémoriser le volume" },
            ["RestartNote"] = new[] { "Some changes take effect after restarting the player.", "بعض التغييرات تُطبق بعد إعادة تشغيل البرنامج.", "Certains changements prennent effet après le redémarrage." },
            ["SeekStep"] = new[] { "Short seek (seconds)", "التقديم القصير (ثانية)", "Saut court (secondes)" },
            ["LongSeekStep"] = new[] { "Long seek (seconds)", "التقديم الطويل (ثانية)", "Saut long (secondes)" },
            ["VolumeStep"] = new[] { "Volume step (%)", "مقدار تغيير الصوت (%)", "Pas du volume (%)" },
            ["ClearHistory"] = new[] { "Clear resume history", "مسح سجل الاستكمال", "Effacer l'historique de reprise" },
            ["HistoryCleared"] = new[] { "Resume history cleared.", "تم مسح سجل الاستكمال.", "Historique de reprise effacé." },
            ["Theme"] = new[] { "Background color", "لون الخلفية", "Couleur d'arrière-plan" },
            ["AccentColor"] = new[] { "Accent color (buttons & progress bar)", "اللون المميز (الأزرار وشريط التقدم)", "Couleur d'accent (boutons et barre)" },
            ["CustomColor"] = new[] { "Custom color (e.g. #D4AF37)", "لون مخصص (مثال ‎#D4AF37)", "Couleur personnalisée (ex. #D4AF37)" },
            ["ApplyColor"] = new[] { "Apply", "تطبيق", "Appliquer" },
            ["Save"] = new[] { "Save", "حفظ", "Enregistrer" },
            ["Cancel"] = new[] { "Cancel", "إلغاء", "Annuler" },
            ["ResetDefaults"] = new[] { "Restore defaults", "استعادة الافتراضي", "Rétablir par défaut" },
            ["ActionCol"] = new[] { "Command", "الأمر", "Commande" },
            ["Shortcut1"] = new[] { "Shortcut", "الاختصار", "Raccourci" },
            ["Shortcut2"] = new[] { "Alternative", "اختصار بديل", "Alternatif" },
            ["KeyHint"] = new[] { "Click a box, then press the key or key combination you want.", "اضغط على الخانة، ثم اضغط الزر أو مجموعة الأزرار التي تريدها.", "Cliquez sur une case, puis appuyez sur la touche ou la combinaison souhaitée." },
            ["KeyMoved"] = new[] { "\"{0}\" was removed from \"{1}\".", "تمت إزالة \"{0}\" من \"{1}\".", "« {0} » a été retiré de « {1} »." },
            ["MouseCol"] = new[] { "Mouse action", "حركة الماوس", "Action de la souris" },
            ["MouseHint"] = new[] { "Choose what each mouse button does over the video.", "اختر وظيفة كل زر من أزرار الماوس فوق الفيديو.", "Choisissez l'action de chaque bouton de la souris sur la vidéo." },
            ["AssocText"] = new[] { "Register Egypt.Player so it appears in \"Open with\" for every video and audio format, then choose it as the default app in Windows settings.", "سجّل Egypt.Player ليظهر في قائمة \"فتح باستخدام\" لكل صيغ الفيديو والصوت، ثم اختره كبرنامج افتراضي من إعدادات ويندوز.", "Enregistrez Egypt.Player pour qu'il apparaisse dans « Ouvrir avec » pour tous les formats vidéo et audio, puis choisissez-le comme application par défaut dans Windows." },
            ["RegisterAssoc"] = new[] { "Register for all video & audio formats", "تسجيل البرنامج لكل صيغ الفيديو والصوت", "Enregistrer pour tous les formats" },
            ["UnregisterAssoc"] = new[] { "Remove registration", "إلغاء التسجيل", "Supprimer l'enregistrement" },
            ["OpenDefaultApps"] = new[] { "Open Windows default apps", "فتح التطبيقات الافتراضية في ويندوز", "Ouvrir les applications par défaut" },
            ["AssocDone"] = new[] { "Done. Egypt.Player now appears in \"Open with\".", "تم. البرنامج يظهر الآن في \"فتح باستخدام\".", "Terminé. Egypt.Player apparaît dans « Ouvrir avec »." },
            ["UnassocDone"] = new[] { "Registration removed.", "تم إلغاء التسجيل.", "Enregistrement supprimé." },
            ["AssocTip"] = new[] { "Tip: right-click any video → Open with → Choose another app → Egypt.Player → tick \"Always\".", "نصيحة: كليك يمين على أي فيديو ← فتح باستخدام ← اختيار تطبيق آخر ← Egypt.Player ← فعّل \"دائمًا\".", "Astuce : clic droit sur une vidéo → Ouvrir avec → Choisir une autre application → Egypt.Player → cochez « Toujours »." },
            ["Version"] = new[] { "Version {0}", "الإصدار {0}", "Version {0}" },
            ["Engine"] = new[] { "Playback engine: libVLC {0}", "محرك التشغيل: libVLC {0}", "Moteur de lecture : libVLC {0}" },
            ["AboutText"] = new[] { "A fast, modern video and audio player that plays almost every format, from the lowest quality up to 4K/8K HDR.", "مشغل فيديو وصوت سريع وعصري يشغّل تقريبًا كل الصيغ، من أقل جودة حتى 4K و8K.", "Un lecteur vidéo et audio rapide et moderne qui lit presque tous les formats, jusqu'à la 4K/8K HDR." },


            // ---------- Always on top ----------
            ["OnTop"] = new[] { "Keep the player above other windows", "إظهار المشغل فوق كل النوافذ", "Garder le lecteur au premier plan" },
            ["OnTop_Never"] = new[] { "Never", "أبدًا", "Jamais" },
            ["OnTop_Playing"] = new[] { "Only while playing", "أثناء التشغيل فقط", "Seulement pendant la lecture" },
            ["OnTop_Always"] = new[] { "Always", "دائمًا", "Toujours" },
            ["OnTopOsd"] = new[] { "On top: {0}", "فوق النوافذ: {0}", "Premier plan : {0}" },

            // ---------- Online subtitles ----------
            ["SubSearch"] = new[] { "Search subtitles online", "البحث عن ترجمة من الإنترنت", "Rechercher des sous-titres en ligne" },
            ["SubQuery"] = new[] { "Movie / episode name", "اسم الفيلم أو الحلقة", "Nom du film / de l'épisode" },
            ["SubLang"] = new[] { "Subtitle language", "لغة الترجمة", "Langue des sous-titres" },
            ["Search"] = new[] { "Search", "بحث", "Rechercher" },
            ["SubSearching"] = new[] { "Searching…", "جارٍ البحث…", "Recherche…" },
            ["SubFound"] = new[] { "{0} subtitles found — best matches for your file are at the top.", "تم العثور على {0} ترجمة — الأنسب لملفك في الأول.", "{0} sous-titres trouvés — les plus adaptés à votre fichier sont en haut." },
            ["SubNone"] = new[] { "No subtitles found. Try a shorter name or another language.", "لم يتم العثور على ترجمة. جرّب اسمًا أقصر أو لغة أخرى.", "Aucun sous-titre trouvé. Essayez un nom plus court ou une autre langue." },
            ["SubDownload"] = new[] { "Download & use", "تحميل وتشغيل", "Télécharger et utiliser" },
            ["SubDownloading"] = new[] { "Downloading…", "جارٍ التحميل…", "Téléchargement…" },
            ["SubLoaded"] = new[] { "Subtitle loaded", "تم تحميل الترجمة", "Sous-titres chargés" },
            ["SubExact"] = new[] { "✓ Exact match", "✓ مطابقة تامة", "✓ Correspondance exacte" },
            ["SubDownloads"] = new[] { "{0} downloads", "{0} تحميل", "{0} téléchargements" },
            ["SubNeedKey"] = new[] { "Add a free API key for at least one site (you can add all three). SubDL and SubSource have the biggest Arabic collections; OpenSubtitles finds subtitles synced exactly to your file. For each site: create a free account, then copy the API key from your profile/API page.", "حط مفتاح API مجاني لموقع واحد على الأقل (والأفضل التلاتة). SubDL وSubSource فيهم أكبر مكتبة ترجمة عربي، وOpenSubtitles بيلاقي الترجمة المتزامنة مع ملفك بالظبط. لكل موقع: اعمل حساب مجاني وبعدين انسخ الـ API key من صفحة البروفايل/API.", "Ajoutez une clé API gratuite pour au moins un site (idéalement les trois). SubDL et SubSource ont les plus grandes collections en arabe ; OpenSubtitles trouve des sous-titres synchronisés exactement avec votre fichier. Pour chaque site : créez un compte gratuit puis copiez la clé API depuis votre profil." },
            ["SubGetKey"] = new[] { "Get a free key", "احصل على مفتاح مجاني", "Obtenir une clé gratuite" },
            ["SubApiKey"] = new[] { "OpenSubtitles.com API key", "مفتاح OpenSubtitles.com API", "Clé API OpenSubtitles.com" },
            ["SubSaveKey"] = new[] { "Save keys", "حفظ المفاتيح", "Enregistrer les clés" },
            ["SubDefaultLang"] = new[] { "Preferred subtitle language", "لغة الترجمة المفضلة", "Langue de sous-titres préférée" },
            ["SubSaveNote"] = new[] { "Downloaded subtitles are saved next to the video, so they load automatically next time.", "الترجمة اللي بتتحمل بتتحفظ جنب الفيديو، فبتشتغل تلقائيًا المرة الجاية.", "Les sous-titres téléchargés sont enregistrés à côté de la vidéo et se chargent automatiquement la fois suivante." },
            ["SubErrKey"] = new[] { "{0}: the API key is not valid.", "{0}: مفتاح API غير صحيح.", "{0} : la clé API n'est pas valide." },
            ["SubErrQuota"] = new[] { "{0}: daily download limit reached, try again tomorrow or pick a result from another site.", "{0}: خلص الحد المسموح للتحميل النهارده، جرّب بكرة أو اختار ترجمة من موقع تاني.", "{0} : quota quotidien atteint, réessayez demain ou choisissez un autre site." },
            ["SubErrNet"] = new[] { "{0}: connection problem ({1})", "{0}: مشكلة في الاتصال ({1})", "{0} : problème de connexion ({1})" },
            ["SubNoVideo"] = new[] { "Play a video first.", "شغّل فيديو الأول.", "Lancez d'abord une vidéo." },
            ["Act_SearchSubtitles"] = new[] { "Search subtitles online", "بحث عن ترجمة من الإنترنت", "Rechercher des sous-titres en ligne" },
            ["Act_ToggleOnTop"] = new[] { "On top of other windows (switch mode)", "فوق كل النوافذ (تبديل الوضع)", "Premier plan (changer de mode)" },

            ["SubNoArchive"] = new[] { "The downloaded file has no subtitle inside.", "الملف اللي اتحمل مافيهوش ترجمة.", "Le fichier téléchargé ne contient aucun sous-titre." },

            // ---------- Window, controls, updates ----------
            ["Interface"] = new[] { "Window & controls", "النافذة والأزرار", "Fenêtre et commandes" },
            ["StartupSize"] = new[] { "Window size when the player opens", "حجم النافذة عند فتح البرنامج", "Taille de la fenêtre à l'ouverture" },
            ["Start_Remember"] = new[] { "Same as last time", "زي آخر مرة", "Comme la dernière fois" },
            ["Start_Maximized"] = new[] { "Maximized", "مكبّرة (Maximize)", "Agrandie" },
            ["Start_Fullscreen"] = new[] { "Full screen", "ملء الشاشة", "Plein écran" },
            ["Start_Half"] = new[] { "Half screen (centered)", "نص الشاشة (في المنتصف)", "Moitié de l'écran (centrée)" },
            ["Start_Custom"] = new[] { "Custom size", "حجم مخصص", "Taille personnalisée" },
            ["WindowFrame"] = new[] { "Window frame", "إطار النافذة", "Cadre de la fenêtre" },
            ["Frame_Normal"] = new[] { "Normal (title bar and frame shown)", "عادي (شريط العنوان والإطار ظاهرين)", "Normal (barre de titre et cadre visibles)" },
            ["Frame_Borderless"] = new[] { "Compact (no title bar)", "مصغّر (بدون شريط عنوان)", "Compact (sans barre de titre)" },
            ["DragToMove"] = new[] { "Drag the video with the mouse to move the window", "اسحب الفيديو بالماوس لتحريك النافذة", "Glisser la vidéo à la souris pour déplacer la fenêtre" },
            ["ShowOsd"] = new[] { "Show on-screen messages (volume, seek, speed…)", "إظهار الرسائل على الشاشة (الصوت، التقديم، السرعة…)", "Afficher les messages à l'écran (volume, avance, vitesse…)" },
            ["AutoHide"] = new[] { "Hide the controls after the mouse leaves them (seconds)", "إخفاء الأزرار بعد ما الماوس يبعد عنها بـ (ثانية)", "Masquer les commandes après le départ de la souris (secondes)" },
            ["ControlButtons"] = new[] { "Buttons shown in the control bar", "الأزرار الظاهرة في شريط التحكم", "Boutons affichés dans la barre de commandes" },
            ["Btn_Previous"] = new[] { "Previous file", "الملف السابق", "Fichier précédent" },
            ["Btn_SkipButtons"] = new[] { "Skip back / forward buttons", "زراير الرجوع والتقديم (ثواني)", "Boutons reculer / avancer" },
            ["SkipSeconds"] = new[] { "Skip buttons (seconds)", "زراير الرجوع والتقديم (ثانية)", "Boutons reculer / avancer (secondes)" },
            ["SeekPreview"] = new[] { "Show a picture of the scene when the mouse is over the progress bar", "اعرض صورة صغيرة للمشهد لما الماوس يقف على شريط التشغيل", "Aperçu de la scène au survol de la barre de lecture" },
            ["SeekPreviewSize"] = new[] { "Scene picture size (%)", "حجم صورة المشهد (%)", "Taille de l'aperçu (%)" },
            ["SkipBackTip"] = new[] { "Back {0} seconds", "رجوع {0} ثانية", "Reculer de {0} secondes" },
            ["SkipFwdTip"] = new[] { "Forward {0} seconds", "تقديم {0} ثانية", "Avancer de {0} secondes" },
            ["Btn_Stop"] = new[] { "Stop", "إيقاف كامل", "Arrêt" },
            ["Btn_Next"] = new[] { "Next file", "الملف التالي", "Fichier suivant" },
            ["Btn_Time"] = new[] { "Time counter", "عداد الوقت", "Compteur de temps" },
            ["Btn_Title"] = new[] { "File name", "اسم الملف", "Nom du fichier" },
            ["Btn_Mute"] = new[] { "Mute", "كتم الصوت", "Muet" },
            ["Btn_VolumeButtons"] = new[] { "Volume − / +", "خفض / رفع الصوت", "Volume − / +" },
            ["Btn_VolumeSlider"] = new[] { "Volume slider and %", "شريط الصوت والنسبة", "Curseur de volume et %" },
            ["Btn_OpenFile"] = new[] { "Open file", "فتح ملف", "Ouvrir un fichier" },
            ["Btn_Subtitles"] = new[] { "Online subtitles", "الترجمة من الإنترنت", "Sous-titres en ligne" },
            ["Btn_Playlist"] = new[] { "Playlist", "قائمة التشغيل", "Liste de lecture" },
            ["Btn_Settings"] = new[] { "Settings", "الإعدادات", "Paramètres" },
            ["Btn_Fullscreen"] = new[] { "Full screen", "ملء الشاشة", "Plein écran" },
            ["Updates"] = new[] { "Updates", "التحديثات", "Mises à jour" },
            ["AutoCheckUpdates"] = new[] { "Check for updates automatically", "البحث عن تحديثات تلقائيًا", "Rechercher les mises à jour automatiquement" },
            ["CheckUpdatesNow"] = new[] { "Check for updates now", "ابحث عن تحديث الآن", "Rechercher maintenant" },
            ["UpdChecking"] = new[] { "Checking…", "جارٍ البحث عن تحديث…", "Recherche…" },
            ["UpdLatest"] = new[] { "You have the latest version.", "عندك أحدث إصدار.", "Vous avez la dernière version." },
            ["UpdNotConfigured"] = new[] { "Updates are not set up in this copy (no update key).", "التحديثات مش متفعّلة في النسخة دي (مفيش مفتاح تحديث).", "Les mises à jour ne sont pas configurées dans cette copie (pas de clé)." },
            ["UpdBadSignature"] = new[] { "the update file is not signed by Egypt.Player — it was ignored for your safety.", "ملف التحديث مش موقّع من Egypt.Player — اتجاهل عشان أمانك.", "le fichier de mise à jour n'est pas signé par Egypt.Player — ignoré pour votre sécurité." },
            ["UpdAvailable"] = new[] { "Egypt.Player {0} is available", "متاح إصدار جديد: Egypt.Player {0}", "Egypt.Player {0} est disponible" },
            ["UpdTitle"] = new[] { "New version available", "يوجد تحديث جديد", "Nouvelle version disponible" },
            ["UpdCurrent"] = new[] { "Your version: {0}", "إصدارك الحالي: {0}", "Votre version : {0}" },
            ["UpdWhatsNew"] = new[] { "What's new", "الجديد في الإصدار", "Nouveautés" },
            ["UpdInstall"] = new[] { "Download & install", "تحميل وتثبيت", "Télécharger et installer" },
            ["UpdLater"] = new[] { "Later", "لاحقًا", "Plus tard" },
            ["UpdSkip"] = new[] { "Skip this version", "تخطي هذا الإصدار", "Ignorer cette version" },
            ["UpdDownloading"] = new[] { "Downloading… {0}%", "جارٍ التحميل… {0}%", "Téléchargement… {0} %" },
            ["UpdStarting"] = new[] { "Installing — the player will close and reopen by itself.", "جارٍ التثبيت — البرنامج هيقفل ويفتح تاني لوحده.", "Installation — le lecteur va se fermer puis se rouvrir." },
            ["SkippedDamaged"] = new[] { "Damaged part skipped", "اتخطّينا جزء تالف في الملف", "Partie endommagée ignorée" },
            ["UpdError"] = new[] { "Update failed: {0}", "فشل التحديث: {0}", "Échec de la mise à jour : {0}" },
            ["UpdStalled"] = new[] { "the internet connection stopped responding. Try again.", "الاتصال بالإنترنت وقف. جرّب تاني.", "la connexion Internet ne répond plus. Réessayez." },
            ["UpdCorrupt"] = new[] { "the downloaded file is incomplete or damaged. Try again.", "الملف اللي اتحمّل ناقص أو بايظ. جرّب تاني.", "le fichier téléchargé est incomplet ou endommagé. Réessayez." },
            ["UpdOpenPage"] = new[] { "Open download page", "فتح صفحة التحميل", "Ouvrir la page de téléchargement" },
            ["UpdateNow"] = new[] { "Update", "تحديث", "Mettre à jour" },


            // ---------- 1.0.1: pictures, captures, title ----------
            ["ImageFiles"] = new[] { "Pictures", "الصور", "Images" },
            ["ShowControlsWhen"] = new[] { "Show the controls", "إظهار الأزرار", "Afficher les commandes" },
            ["Ctl_Bottom"] = new[] { "Only when the mouse comes near them (hide 1 s after it leaves)", "لما الماوس يقرب منها بس (وتختفي بعد ما يبعد)", "Seulement quand la souris s'en approche" },
            ["Ctl_AnyMove"] = new[] { "On any mouse movement", "مع أي حركة للماوس", "À chaque mouvement de la souris" },
            ["ShowTopTitle"] = new[] { "Show the file name in big bold letters at the top", "إظهار اسم الملف بخط كبير وعريض فوق", "Afficher le nom du fichier en grand et en gras en haut" },
            ["TitleSize"] = new[] { "Font size", "حجم الخط", "Taille du texte" },
            ["PicturesCaptures"] = new[] { "Pictures, screenshots & clips", "الصور واللقطات والمقاطع", "Images, captures et extraits" },
            ["SlideshowSeconds"] = new[] { "Slideshow: seconds per picture", "عرض الصور: عدد الثواني لكل صورة", "Diaporama : secondes par image" },
            ["CaptureFolder"] = new[] { "Save screenshots and clips in", "حفظ الصور والمقاطع المسجلة في", "Enregistrer les captures et extraits dans" },
            ["Browse"] = new[] { "Browse…", "استعراض…", "Parcourir…" },
            ["SlidePaused"] = new[] { "Slideshow paused", "تم إيقاف عرض الصور", "Diaporama en pause" },
            ["SlidePlaying"] = new[] { "Slideshow", "عرض الصور", "Diaporama" },
            ["RecordTip"] = new[] { "Record a clip (press again to stop)", "تسجيل مقطع (اضغط تاني للإيقاف)", "Enregistrer un extrait (appuyez à nouveau pour arrêter)" },
            ["RecStop"] = new[] { "Stop recording and save", "إيقاف التسجيل والحفظ", "Arrêter et enregistrer" },
            ["RecStarted"] = new[] { "● Recording… press R again to stop", "● جارٍ التسجيل… اضغط R تاني للإيقاف", "● Enregistrement… appuyez sur R pour arrêter" },
            ["RecTooShort"] = new[] { "The clip is too short", "المقطع قصير جدًا", "L'extrait est trop court" },
            ["RecNotAvailable"] = new[] { "Play a video to record a clip", "شغّل فيديو عشان تسجّل مقطع", "Lancez une vidéo pour enregistrer un extrait" },
            ["RecSaving"] = new[] { "Saving the clip…", "جارٍ حفظ المقطع…", "Enregistrement de l'extrait…" },
            ["RecSaved"] = new[] { "Clip saved ({0})", "تم حفظ المقطع ({0})", "Extrait enregistré ({0})" },
            ["RecFailed"] = new[] { "Could not save the clip: {0}", "تعذر حفظ المقطع: {0}", "Impossible d'enregistrer l'extrait : {0}" },
            ["CapSaveAs"] = new[] { "Save as…", "حفظ باسم…", "Enregistrer sous…" },
            ["CapCopy"] = new[] { "Copy", "نسخ", "Copier" },
            ["CapShowFolder"] = new[] { "Show in folder", "إظهار في المجلد", "Afficher dans le dossier" },
            ["CapCopied"] = new[] { "Copied — paste it anywhere", "تم النسخ — الصقه في أي مكان", "Copié — collez-le où vous voulez" },
            ["CapSavedTo"] = new[] { "Saved: {0}", "تم الحفظ: {0}", "Enregistré : {0}" },
            ["CapDragHint"] = new[] { "Tip: drag this card into any folder to save it there", "نصيحة: اسحب الكارت ده لأي فولدر عشان تحفظه فيه", "Astuce : glissez cette carte vers un dossier pour l'y enregistrer" },
            ["Btn_Screenshot"] = new[] { "Screenshot", "التقاط صورة", "Capture d'écran" },
            ["Btn_Record"] = new[] { "Record a clip", "تسجيل مقطع", "Enregistrer un extrait" },
            ["Act_RecordClip"] = new[] { "Record a clip (start / stop)", "تسجيل مقطع (بدء / إيقاف)", "Enregistrer un extrait (début / fin)" },


            // ---------- 1.0.3 ----------
            ["WinMinimize"] = new[] { "Minimize", "تصغير", "Réduire" },
            ["WinMaximize"] = new[] { "Maximize", "تكبير", "Agrandir" },
            ["WinRestore"] = new[] { "Restore", "استعادة الحجم", "Restaurer" },
            ["ExitFullscreenTip"] = new[] { "Exit full screen", "الخروج من ملء الشاشة", "Quitter le plein écran" },
            ["AudioVisual"] = new[] { "While music plays, show", "أثناء تشغيل الصوت اعرض", "Pendant la musique, afficher" },
            ["Vis_Spectrum"] = new[] { "Spectrum (bars)", "Spectrum (أعمدة الصوت)", "Spectre (barres)" },
            ["Vis_Spectrum3D"] = new[] { "3D spectrum", "Spectrum ثلاثي الأبعاد", "Spectre 3D" },
            ["Vis_Goom"] = new[] { "Goom (colourful, MilkDrop-style)", "Goom (ألوان متحركة زي MilkDrop)", "Goom (coloré, style MilkDrop)" },
            ["Vis_ProjectM"] = new[] { "projectM / MilkDrop (experimental)", "projectM / MilkDrop (تجريبي)", "projectM / MilkDrop (expérimental)" },
            ["Vis_Scope"] = new[] { "Oscilloscope (sound wave)", "موجة الصوت", "Oscilloscope (onde)" },
            ["Vis_None"] = new[] { "Album cover only", "صورة الألبوم بس", "Pochette seulement" },


            // ---------- 1.0.4 ----------
            ["MiniEnter"] = new[] { "Mini player", "المشغل المصغّر", "Mini lecteur" },
            ["MiniExit"] = new[] { "Back to the big window", "الرجوع للنافذة الكبيرة", "Revenir à la grande fenêtre" },
            ["Act_ToggleMini"] = new[] { "Mini player on / off", "المشغل المصغّر / الكبير", "Mini lecteur on / off" },
            ["Btn_Mini"] = new[] { "Mini player", "المشغل المصغّر", "Mini lecteur" },
            ["AutoMiniForAudio"] = new[] { "Switch to the mini player when a music file plays", "التحويل للمشغل المصغّر تلقائيًا عند تشغيل ملف صوت", "Passer en mini lecteur pour la musique" },
            ["MiniOnTop"] = new[] { "Keep the mini player above other windows", "المشغل المصغّر يفضل فوق كل النوافذ", "Garder le mini lecteur au premier plan" },
            ["Skins"] = new[] { "Skins (ready-made looks)", "السكنات (أشكال جاهزة)", "Skins (styles prêts à l'emploi)" },
            ["BarOpacity"] = new[] { "Control bar transparency", "شفافية شريط التحكم", "Transparence de la barre de commandes" },
            ["Skin_EgyptGold"] = new[] { "Egypt Gold", "ذهب مصر", "Or d'Égypte" },
            ["Skin_Pharaoh"] = new[] { "Pharaoh", "فرعوني", "Pharaon" },
            ["Skin_Nile"] = new[] { "Nile", "النيل", "Nil" },
            ["Skin_Neon"] = new[] { "Neon", "نيون", "Néon" },
            ["Skin_Glass"] = new[] { "Glass", "زجاجي", "Verre" },
            ["Skin_Royal"] = new[] { "Royal", "ملكي", "Royal" },
            ["Skin_Ruby"] = new[] { "Ruby", "ياقوتي", "Rubis" },
            ["Skin_Forest"] = new[] { "Forest", "أخضر", "Forêt" },
            ["Skin_Daylight"] = new[] { "Daylight", "نهاري", "Jour" },

            ["Contact"] = new[] { "Contact / support", "للتواصل والدعم", "Contact / assistance" },
            ["BuiltBy"] = new[] { "Built with the help of Eng. Osama El-Desouky — Mansoura", "تم البناء بمساعده م.أسامه الدسوقي المنصوره", "Réalisé avec l'aide de l'ing. Osama El-Desouky — Mansourah" },

            ["EngineLoading"] = new[] { "Getting the player ready…", "جارٍ تجهيز المشغل…", "Préparation du lecteur…" },

            // ---------- Themes ----------
            ["Theme_Black"] = new[] { "Black", "أسود", "Noir" },
            ["Theme_Midnight"] = new[] { "Midnight blue", "أزرق ليلي", "Bleu nuit" },
            ["Theme_Graphite"] = new[] { "Graphite", "رمادي داكن", "Graphite" },
            ["Theme_Nile"] = new[] { "Nile green", "أخضر النيل", "Vert du Nil" },
            ["Theme_Desert"] = new[] { "Desert night", "ليل الصحراء", "Nuit du désert" },
            ["Theme_Light"] = new[] { "Light", "فاتح", "Clair" },

            // ---------- Actions ----------
            ["Act_None"] = new[] { "(nothing)", "(لا شيء)", "(rien)" },
            ["Act_PlayPause"] = new[] { "Play / Pause", "تشغيل / إيقاف مؤقت", "Lecture / Pause" },
            ["Act_Stop"] = new[] { "Stop", "إيقاف كامل", "Arrêt" },
            ["Act_Next"] = new[] { "Next file", "الملف التالي", "Fichier suivant" },
            ["Act_Previous"] = new[] { "Previous file", "الملف السابق", "Fichier précédent" },
            ["Act_SeekForward"] = new[] { "Seek forward", "تقديم", "Avancer" },
            ["Act_SeekBackward"] = new[] { "Seek backward", "ترجيع", "Reculer" },
            ["Act_SeekForwardLong"] = new[] { "Seek forward (long)", "تقديم كبير", "Avancer (long)" },
            ["Act_SeekBackwardLong"] = new[] { "Seek backward (long)", "ترجيع كبير", "Reculer (long)" },
            ["Act_VolumeUp"] = new[] { "Volume up", "رفع الصوت", "Volume +" },
            ["Act_VolumeDown"] = new[] { "Volume down", "خفض الصوت", "Volume -" },
            ["Act_Mute"] = new[] { "Mute / unmute", "كتم / تشغيل الصوت", "Muet / son" },
            ["Act_ToggleFullscreen"] = new[] { "Full screen on / off", "ملء الشاشة / تصغير", "Plein écran on / off" },
            ["Act_ExitFullscreen"] = new[] { "Exit full screen", "الخروج من ملء الشاشة", "Quitter le plein écran" },
            ["Act_SpeedUp"] = new[] { "Faster", "تسريع", "Plus rapide" },
            ["Act_SpeedDown"] = new[] { "Slower", "إبطاء", "Plus lent" },
            ["Act_SpeedReset"] = new[] { "Normal speed", "السرعة العادية", "Vitesse normale" },
            ["Act_FrameStep"] = new[] { "Next frame", "الإطار التالي", "Image suivante" },
            ["Act_TogglePlaylist"] = new[] { "Show / hide playlist", "إظهار / إخفاء قائمة التشغيل", "Afficher / masquer la liste" },
            ["Act_OpenFile"] = new[] { "Open file", "فتح ملف", "Ouvrir un fichier" },
            ["Act_OpenFolder"] = new[] { "Open folder", "فتح مجلد", "Ouvrir un dossier" },
            ["Act_Screenshot"] = new[] { "Take screenshot", "التقاط صورة", "Capture d'écran" },
            ["Act_Settings"] = new[] { "Settings", "الإعدادات", "Paramètres" },
            ["Act_ContextMenu"] = new[] { "Show menu", "إظهار القائمة", "Afficher le menu" },
            ["Act_Exit"] = new[] { "Exit", "خروج", "Quitter" },

            // ---------- Mouse triggers ----------
            ["Mouse_LeftClick"] = new[] { "Left click", "ضغطة زر يسار", "Clic gauche" },
            ["Mouse_LeftDoubleClick"] = new[] { "Left double-click", "دبل كليك يسار", "Double-clic gauche" },
            ["Mouse_RightClick"] = new[] { "Right click", "ضغطة زر يمين", "Clic droit" },
            ["Mouse_MiddleClick"] = new[] { "Middle click (wheel)", "ضغطة العجلة", "Clic milieu (molette)" },
            ["Mouse_WheelUp"] = new[] { "Wheel up", "العجلة لأعلى", "Molette vers le haut" },
            ["Mouse_WheelDown"] = new[] { "Wheel down", "العجلة لأسفل", "Molette vers le bas" },
            ["Mouse_CtrlWheelUp"] = new[] { "Ctrl + wheel up", "Ctrl + العجلة لأعلى", "Ctrl + molette haut" },
            ["Mouse_CtrlWheelDown"] = new[] { "Ctrl + wheel down", "Ctrl + العجلة لأسفل", "Ctrl + molette bas" },
            ["Mouse_XButton1"] = new[] { "Side button (back)", "الزر الجانبي (رجوع)", "Bouton latéral (arrière)" },
            ["Mouse_XButton2"] = new[] { "Side button (forward)", "الزر الجانبي (أمام)", "Bouton latéral (avant)" },
        };
    }
}
