using System;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using DeskPins.Core;
using DeskPins.App;

namespace DeskPins.Tests
{
    internal static class Program
    {
        private static int checks;
        private static string auditDirectory;
        private static void Check(bool condition, string name) { if (!condition) throw new Exception("FAIL: " + name); checks++; Console.WriteLine("PASS " + name); }
        [DllImport("user32.dll", EntryPoint = "GetWindowLongPtrW")] private static extern IntPtr GetWindowLongPtr(IntPtr h, int index);
        [DllImport("user32.dll")] private static extern IntPtr SendMessage(IntPtr h, int msg, IntPtr w, IntPtr l);
        [StructLayout(LayoutKind.Sequential)] private struct NativeWindowRect { public int Left, Top, Right, Bottom; }
        [DllImport("user32.dll")] private static extern bool GetWindowRect(IntPtr h, out NativeWindowRect rect);
        private static void Throws(Action action, string name) { bool threw = false; try { action(); } catch { threw = true; } Check(threw, name); }
        [STAThread]
        private static int Main(string[] args)
        {
            auditDirectory = DeskPins.App.Program.Option(args, "--audit-dir");
            if (args.Length >= 2 && args[0] == "--seed") { string target = args[1]; Directory.CreateDirectory(target); using (var lib = new NoteLibrary(Path.Combine(target, "deskpins.db"))) { for (int i = 0; i < 10; i++) { var n = lib.Create(); n.Title = "Sample " + i; n.PlainText = "Sample desktop note " + i; n.Body = Encoding.ASCII.GetBytes(@"{\rtf1 Sample desktop note}"); lib.Save(n); } } return 0; }
            string dir = Path.Combine(Path.GetTempPath(), "DeskPins-tests-" + Guid.NewGuid().ToString("N")); Directory.CreateDirectory(dir);
            try
            {
                Schedules(); Encryption(); Storage(dir); EncryptedEdits(dir); OriginalImport(dir); Packets(); ResizeGeometry(); if (args.Contains("--ui")) { UiTests(dir); }
                Console.WriteLine(checks + " checks passed."); return 0;
            }
            catch (Exception ex) { Console.Error.WriteLine(ex); return 1; }
            finally { try { Directory.Delete(dir, true); } catch (IOException) { } }
        }
        private static void Schedules()
        {
            var rule = new RepeatRule { Kind = RepeatKind.Daily, StartLocal = new DateTime(2026, 1, 1, 9, 0, 0) }; Check(RepeatSchedule.Next(rule, new DateTime(2026, 1, 1, 9, 0, 0)) == new DateTime(2026, 1, 2, 9, 0, 0), "daily next strictly after");
            rule.Kind = RepeatKind.Weekly; rule.WeekDays = 1; Check(RepeatSchedule.Next(rule, new DateTime(2026, 1, 6, 10, 0, 0)).Value.DayOfWeek == DayOfWeek.Monday, "weekly selected day"); rule.WeekDays = 0; Throws(() => RepeatSchedule.Next(rule, new DateTime(2026, 1, 6)), "empty weekdays rejected");
            rule.Kind = RepeatKind.MonthlyDay; rule.Day = 31; Check(RepeatSchedule.Next(rule, new DateTime(2026, 2, 1)).Value == new DateTime(2026, 2, 28, 9, 0, 0), "monthly day clamps February"); Check(RepeatSchedule.Next(rule, new DateTime(2028, 2, 1)).Value.Day == 29, "leap February");
            rule.Kind = RepeatKind.MonthlyPosition; rule.WeekDay = (int)DayOfWeek.Friday; rule.Position = -1; Check(RepeatSchedule.Next(rule, new DateTime(2026, 2, 1)).Value == new DateTime(2026, 2, 27, 9, 0, 0), "last weekday of month");
            rule.Kind = RepeatKind.Yearly; rule.Month = 2; rule.Day = 29; Check(RepeatSchedule.Next(rule, new DateTime(2027, 1, 1)).Value.Day == 28, "yearly leap clamp");
            rule.Kind = RepeatKind.Interval; rule.Interval = 30; rule.IntervalUnit = 0; Check(RepeatSchedule.Next(rule, new DateTime(2026, 1, 1, 10, 0, 0)) == new DateTime(2026, 1, 1, 10, 30, 0), "interval skip missed times"); rule.EndLocal = new DateTime(2026, 1, 1, 10, 15, 0); Check(RepeatSchedule.Next(rule, new DateTime(2026, 1, 1, 10, 0, 0)) == null, "recurrence end date");
            Check(WindowMatch.Wildcard("Document - Editor", "* - Editor"), "wildcard title"); Check(!WindowMatch.Wildcard("Document - Browser", "* - Editor"), "wildcard negative");
            rule = new RepeatRule { Kind = RepeatKind.Weekly, StartLocal = new DateTime(2027, 1, 1), WeekDays = 0 }; Throws(() => RepeatSchedule.Next(rule, new DateTime(2026, 1, 1)), "empty weekdays rejected before start");
            rule = new RepeatRule { Kind = RepeatKind.Daily, StartLocal = DateTime.MinValue }; Check(RepeatSchedule.Next(rule, DateTime.MaxValue) == null, "date overflow terminates recurrence");
            rule = new RepeatRule { Kind = RepeatKind.Weekly, StartLocal = new DateTime(2027, 1, 3, 9, 0, 0), WeekDays = 1 }; Check(RepeatSchedule.Next(rule, new DateTime(2027, 1, 1)) == new DateTime(2027, 1, 4, 9, 0, 0), "future recurrence start respects selected weekday");
            rule.Kind = RepeatKind.MonthlyDay; rule.Day = 15; Check(RepeatSchedule.Next(rule, new DateTime(2027, 1, 1)) == new DateTime(2027, 1, 15, 9, 0, 0), "future recurrence start respects monthly day");
        }
        private static void Encryption()
        {
            byte[] data = Encoding.UTF8.GetBytes("机密便签 · 😀"); var encrypted = Crypto.Protect(data, "correct horse"); Check(Crypto.Unprotect(encrypted, "correct horse").SequenceEqual(data), "authenticated AES round trip"); Check(!encrypted.SequenceEqual(Crypto.Protect(data, "correct horse")), "random salt and IV"); Throws(() => Crypto.Unprotect(encrypted, "wrong"), "wrong password rejected"); encrypted[40] ^= 1; Throws(() => Crypto.Unprotect(encrypted, "correct horse"), "tamper rejected");
        }
        private static void Storage(string dir)
        {
            string file = Path.Combine(dir, "store.db"), backup = Path.Combine(dir, "backup.db"); string id;
            using (var lib = new NoteLibrary(file))
            {
                var n = lib.Create(); id = n.Id; Check(id.Length == 32 && id.All(Uri.IsHexDigit), "note id is a random 32-char GUID without dashes"); var numbered = lib.Create(); Check(n.Number == 1 && numbered.Number == 2, "note numbers start at 1 and increment"); Check(id != numbered.Id, "created notes receive distinct ids"); n.Title = "测试便签"; n.Body = Encoding.ASCII.GetBytes(@"{\rtf1 hello}"); n.PlainText = "Unicode 中文_100%"; lib.Save(n); Check(lib.Search("中文_100%").Count() == 1, "Unicode and escaped LIKE search"); Check(lib.Search("' OR 1=1 --").Count() == 0, "parameterized search"); Check(!lib.Search("StateUtc").Any(), "search excludes metadata property names"); Check(lib.Search(id.Substring(0, 8)).Any(x => x.Id == id), "search matches a note id prefix"); Check(lib.Search(numbered.Number.ToString()).Any(x => x.Id == numbered.Id), "search matches a note number");
                lib.Move(n, NoteState.Closed); Check(lib.Notes[id].State == NoteState.Closed, "close is recoverable"); lib.Move(n, NoteState.Desktop); Check(lib.Notes[id].Body.Length > 0, "restore retains content");
                lib.Repository.Backup(backup); n.PlainText = "changed"; lib.Save(n); lib.Repository.ImportBackup(backup, false); lib.Reload(); lib.Load(lib.Notes[id]); Check(lib.Notes[id].PlainText.Contains("中文"), "transactional restore original content");
                int count = lib.Notes.Count; Throws(() => lib.Repository.Transaction(() => { lib.Repository.Delete(id); throw new IOException("fault injection"); }), "transaction failure"); Check(lib.Repository.LoadMetadata().Count == count, "transaction rollback");
                n = lib.Notes[id]; lib.Sleep(n, DateTime.UtcNow.AddSeconds(-1)); lib.Tick(DateTime.UtcNow); Check(n.State == NoteState.Desktop && n.WakeUtc == null, "missed sleep wakes on start");
                var recurring = lib.Create(); recurring.PlainText = "recurring"; lib.Save(recurring); lib.Sleep(recurring, DateTime.UtcNow.AddHours(-4), new RepeatRule { Kind = RepeatKind.Interval, StartLocal = DateTime.Now.AddHours(-4), Interval = 1, IntervalUnit = 1 }); lib.Tick(DateTime.UtcNow); Check(lib.Notes.Values.Count(x => x.RecurrenceSourceId == recurring.Id) == 1, "one recurrence after missed times"); recurring.WakeUtc = DateTime.UtcNow.AddSeconds(-1); lib.Tick(DateTime.UtcNow); Check(lib.Notes.Values.Count(x => x.RecurrenceSourceId == recurring.Id) == 1, "prevent recurrence duplicates");
                var alarm = lib.Create(); int alarmCount = 0; lib.Alarm += a => alarmCount++; alarm.AlarmUtc = DateTime.UtcNow.AddSeconds(-1); lib.Save(alarm); lib.Tick(DateTime.UtcNow); lib.Tick(DateTime.UtcNow); Check(alarmCount == 1, "alarm delivered once");
                lib.Sleep(alarm, DateTime.UtcNow.AddDays(1)); alarm.AlarmUtc = DateTime.UtcNow.AddSeconds(-1); lib.Save(alarm); lib.Tick(DateTime.UtcNow); Check(alarmCount == 1 && lib.NextDue() > DateTime.UtcNow, "dormant alarm does not fire or spin timer");
                int woke = 0; lib.Woke += x => woke++; var waking = lib.Create(); waking.WakeSound = true; waking.WakeAlarm = false; lib.Sleep(waking, DateTime.UtcNow.AddSeconds(-1)); lib.Tick(DateTime.UtcNow); Check(woke == 1 && alarmCount == 1, "wake sound is independent of alarm");
                int initial = lib.Notes.Count; var originalCatalog = lib.Catalog.Folders.Count; int notifications = 0; lib.Changed += () => notifications++;
                Throws(() => lib.Atomic(() => { lib.Create(); lib.Catalog.Folders.Add(new Folder()); lib.SaveCatalog(); throw new IOException("simulated failed import"); }), "atomic library import failure");
                Check(lib.Notes.Count == initial && lib.Repository.LoadMetadata().Count == initial && lib.Catalog.Folders.Count == originalCatalog, "atomic rollback restores database and in-memory library");
                Check(notifications == 1, "transaction publishes one consistent notification");
                Throws(() => lib.Atomic(() => { lib.Repository.ReceiveOnce("retry-test"); throw new IOException(); }), "transfer receipt rolls back with note"); Check(lib.Repository.ReceiveOnce("retry-test") && !lib.Repository.ReceiveOnce("retry-test"), "transfer retry receipt is idempotent");
                var folder = new Folder { Name = "Encrypted", Encrypted = true }; lib.Catalog.Folders.Add(folder); lib.Unlock("password"); var secure = lib.Create(); secure.Body = Encoding.UTF8.GetBytes("secret bytes"); secure.PlainText = "hidden body"; lib.Save(secure); lib.Move(secure, NoteState.Stored, folder.Id); Check(secure.Encrypted && secure.Body == null, "encrypted note unloaded"); lib.Lock(); Throws(() => lib.Load(secure), "locked content rejected"); lib.Unlock("password"); lib.Load(secure); Check(Encoding.UTF8.GetString(secure.Body) == "secret bytes", "encrypted store round trip"); lib.Lock(); Check(!lib.Search("hidden body").Any(), "encrypted body excluded from search");
                lib.Delete(lib.Notes[id]); Check(!lib.Notes.ContainsKey(id), "delete removes metadata");
            }
            using (var lib = new NoteLibrary(file))
            {
                Check(!lib.Notes.ContainsKey(id), "deleted note does not return");
                Check(lib.Notes.Values.All(n => n.Body == null), "lazy content at startup");
                int nextNumber = lib.Catalog.NextNoteNumber; var next = lib.Create();
                Check(next.Number == nextNumber, "note numbers continue across reload");
                int expected = nextNumber + 1; next.Number = 0; lib.Save(next); lib.Reload();
                Check(lib.Notes[next.Id].Number == expected, "note without a number receives the next sequence on reload");
                Check(lib.Create().Number == expected + 1, "number high-water continues after legacy normalization");
                string mergeFile = Path.Combine(dir, "merge-source.db");
                using (var source = new NoteLibrary(mergeFile)) { var a = source.Create(); a.Title = "Merge A"; source.Save(a); var b = source.Create(); b.Title = "Merge B"; source.Save(b); }
                int before = lib.Notes.Count;
                lib.Repository.ImportBackup(mergeFile, true); lib.Reload();
                Check(lib.Notes.Count == before + 2, "merged backup notes are imported");
                var numbers = lib.Notes.Values.Select(x => x.Number).ToArray();
                Check(numbers.All(x => x > 0) && numbers.Distinct().Count() == numbers.Length, "merged backup notes receive unique local numbers");
                Check(lib.Create().Number == numbers.Max() + 1, "number high-water advances after merged import");
            }
            using (var lib = new NoteLibrary(file))
            {
                foreach (var legacy in lib.Notes.Values) { legacy.Number = 0; lib.Repository.Save(legacy); }
                lib.Catalog.NextNoteNumber = 1; lib.Repository.SaveCatalog(lib.Catalog);
            }
            using (var lib = new NoteLibrary(file))
            {
                int legacyCount = lib.Notes.Count;
                Check(lib.Notes.Values.Select(n => n.Number).OrderBy(n => n).SequenceEqual(Enumerable.Range(1, legacyCount)), "legacy notes without numbers are renumbered from 1");
                Check(lib.Create().Number == legacyCount + 1, "legacy renumbering continues the sequence");
            }
            string legacyCatalog = Json.Text(new Catalog());
            legacyCatalog = legacyCatalog.Substring(0, legacyCatalog.Length - 1) + ",\"Friends\":[{\"Id\":\"legacy\",\"Name\":\"旧联系人\",\"Address\":\"127.0.0.1\",\"Email\":\"legacy@example.com\",\"Group\":\"\",\"Favorite\":1,\"Separator\":false}]}";
            var loadedLegacy = Json.Read<Catalog>(legacyCatalog);
            Check(loadedLegacy != null && typeof(Catalog).GetProperty("Friends") == null, "legacy contact list is ignored after removal");
            string legacyFile = Path.Combine(dir, "legacy-catalog.db");
            using (var repo = new NoteRepository(legacyFile))
            {
                using (var db = new Sqlite(legacyFile)) db.Run("INSERT OR REPLACE INTO catalog(id,payload) VALUES(1,?);", legacyCatalog);
                repo.LoadCatalog();
                using (var db = new Sqlite(legacyFile)) Check(!((string)db.Query("SELECT payload FROM catalog WHERE id=1;")[0][0]).Contains("Friends"), "legacy contact list is purged from the catalog on load");
            }
            string foreign = Path.Combine(dir, "foreign.db"); using (var db = new Sqlite(foreign)) db.Execute("CREATE TABLE unrelated(value TEXT); INSERT INTO unrelated VALUES('keep');"); var original = File.ReadAllBytes(foreign); Throws(() => { using (var repo = new NoteRepository(foreign)) { } }, "foreign database rejected"); Check(File.ReadAllBytes(foreign).SequenceEqual(original), "foreign database remains unchanged");
        }
        private static void OriginalImport(string dir)
        {
            var file = Path.Combine(dir, "stickies.db"); using (var db = new Sqlite(file)) { db.Execute("CREATE TABLE stickies([key] INTEGER,noteclass INTEGER,flags INTEGER,title TEXT,colour INTEGER,category INTEGER);CREATE TABLE stickiesproperties([key] INTEGER,[type] INTEGER,t_b INTEGER,t_i INTEGER,t_d TEXT,t_s TEXT);CREATE TABLE content_rtf([key] INTEGER,rtf BLOB,search TEXT);CREATE TABLE categories([key] INTEGER,name TEXT,parent INTEGER);INSERT INTO categories VALUES(1,'Imported folder',NULL);INSERT INTO stickies VALUES(1,6,0,'Original',11862015,1);INSERT INTO stickies VALUES(2,6,4,'Encrypted',11862015,1);INSERT INTO stickiesproperties VALUES(1,18,NULL,222,NULL,NULL);INSERT INTO stickiesproperties VALUES(1,23,NULL,310,NULL,NULL);"); db.Run("INSERT INTO content_rtf VALUES(?,?,?);", 1, Encoding.ASCII.GetBytes(@"{\rtf1 Original text}"), "Original text"); }
            byte[] before = File.ReadAllBytes(file); var result = StickiesImporter.Read(file); Check(result.Notes.Count == 1 && result.EncryptedSkipped == 1, "v10 encrypted rows explicitly skipped"); Check(result.Notes[0].State == NoteState.Stored && result.Notes[0].Left == 222 && result.Notes[0].Width == 310, "v10 state and position mapping"); Check(result.Catalog.Folders.Single().Id == result.Notes[0].FolderId, "v10 folder mapping"); Check(result.Notes[0].PlainText == "Original text" && result.Notes[0].Body.Length > 0, "v10 content import"); Check(before.SequenceEqual(File.ReadAllBytes(file)), "v10 import never writes source");
        }
        private static void EncryptedEdits(string dir)
        {
            string file = Path.Combine(dir, "encrypted-edits.db"); string id;
            using (var lib = new NoteLibrary(file))
            {
                var folder = new Folder { Name = "Secure", Encrypted = true }; lib.Catalog.Folders.Add(folder); lib.Unlock("test-password");
                var n = lib.Create(); id = n.Id; n.Body = Encoding.UTF8.GetBytes("original"); lib.Save(n); lib.Move(n, NoteState.Stored, folder.Id);
                lib.Load(n); lib.Load(n); Check(n.Encrypted && Encoding.UTF8.GetString(n.Body) == "original", "encrypted repeated load keeps persisted flag");
                n.Body = Encoding.UTF8.GetBytes("edited secure payload"); lib.Save(n); Check(n.Encrypted && n.Body == null, "encrypted edit remains encrypted and unloaded");
                lib.Lock(); lib.Unlock("test-password"); lib.Load(n); Check(Encoding.UTF8.GetString(n.Body) == "edited secure payload", "encrypted edit survives relock");
                lib.Lock(); Throws(() => lib.SetFolderEncrypted(folder, false), "encryption change requires unlock");
                n.Title = "Renamed while locked"; lib.Save(n); Check(n.Body == null && n.Encrypted, "locked metadata save avoids loading body");
                lib.Unlock("test-password"); lib.SetFolderEncrypted(folder, false); Check(!n.Encrypted && Encoding.UTF8.GetString(n.Body) == "edited secure payload", "disabling folder encryption persists plaintext");
                lib.SetFolderEncrypted(folder, true); lib.Reload(); Check(lib.SessionPassword == null && lib.Notes[id].Encrypted && lib.Notes[id].Body == null, "reload relocks encrypted store after restore"); lib.Lock();
            }
            using (var lib = new NoteLibrary(file)) { var n = lib.Notes[id]; lib.Unlock("test-password"); lib.Load(n); Check(Encoding.UTF8.GetString(n.Body) == "edited secure payload", "encrypted edit survives process restart"); lib.Move(n, NoteState.Desktop); Check(!n.Encrypted && !n.ContentDecrypted, "restore from encrypted store clears ciphertext state"); }
        }
        private static void Packets()
        {
            var n = new Note { Title = "Note", PlainText = "line 1\nline 2", Body = Encoding.ASCII.GetBytes(@"{\rtf1 test}"), Secret = true, Color = "#FF1122" }; string encoded = Transfer.EncodeSticky(n); var decoded = Transfer.DecodeSticky(encoded); Check(decoded.PlainText == n.PlainText && decoded.Secret && decoded.Color == n.Color, "Stickies wire properties"); Check(decoded.Body.SequenceEqual(n.Body), "RTF wire round trip");
            n.Left = -300; n.Top = 420; decoded = Transfer.DecodeSticky(Transfer.EncodeSticky(n, 53000)); Check(decoded.Left == n.Left && decoded.Top == n.Top && decoded.SourcePort == 53000, "wire position and reply port");
            var listener = new TcpListener(IPAddress.Loopback, 0); listener.Start(); try { var incoming = listener.AcceptTcpClientAsync(); Transfer.SendAsync(n, "127.0.0.1:" + ((IPEndPoint)listener.LocalEndpoint).Port, 53000).GetAwaiter().GetResult(); using (var client = incoming.GetAwaiter().GetResult()) { client.ReceiveTimeout = 5000; var received = Transfer.DecodeSticky(Transfer.ReadFrame(client.GetStream())); Check(received.PlainText == n.PlainText && received.SourcePort == 53000, "TCP loopback note transfer"); } } finally { listener.Stop(); }
            foreach (int size in new[] { 0, 20, 254, 255, 65534, 65535, 100000 }) { string text = new string('a', size); using (var s = new MemoryStream(Transfer.Frame(text))) Check(Transfer.ReadFrame(s) == text, "CArchive frame size " + size); }
            Throws(() => Transfer.ReadFrame(new MemoryStream(new byte[] { 255, 255, 255, 255, 255, 255, 127 })), "oversized frame rejected"); Throws(() => Transfer.ReadFrame(new MemoryStream(new byte[] { 4, 1 })), "truncated frame rejected");
            var package = Json.Read<NotePackage>(Json.Bytes(NotePackage.From(n))); var imported = package.Import(); Check(imported.Id != n.Id && imported.PlainText == n.PlainText && imported.State == NoteState.Desktop, "portable note import");
        }
        private static void ResizeGeometry()
        {
            var start = new Rect(100, 200, 260, 190);
            var bottomRight = WindowResize.Calculate(start, false, true, false, true, 40, 30, 100, 40);
            Check(bottomRight == new Rect(100, 200, 300, 220), "resize from right and bottom");
            var topLeft = WindowResize.Calculate(start, true, false, true, false, -50, -20, 100, 40);
            Check(topLeft == new Rect(50, 180, 310, 210), "resize from left and top keeps opposite edges fixed");
            var clamped = WindowResize.Calculate(start, false, true, false, true, -1000, -1000, 100, 40);
            Check(clamped.Width == 100 && clamped.Height == 40 && clamped.Left == 100 && clamped.Top == 200, "resize respects minimum size");
            var stack = new NoteStack { Width = 240, Height = 60 };
            var roundTrip = Json.Read<NoteStack>(Json.Bytes(stack));
            Check(roundTrip.Width == 240 && roundTrip.Height == 60, "stack size persists in JSON");
            var catalog = new Catalog(); catalog.Stacks.Add(new NoteStack { Width = 0, Height = 0 }); catalog.Normalize();
            Check(catalog.Stacks[0].Width == 180 && catalog.Stacks[0].Height == 44, "legacy stack sizes receive defaults");
            var settings = new Settings { DisabledShortcuts = null }; settings.Normalize();
            Check(settings.DisabledShortcuts != null, "disabled shortcut memory normalizes");
            var migrated = new Settings { Version = 0, DoubleClickRoll = true }; migrated.Normalize();
            Check(migrated.Version == 6 && migrated.SnapDistance == 10 && migrated.LinksClickable && migrated.ClickMakesVisible && migrated.AlarmSoundEnabled && migrated.MarkdownAutoFormat && migrated.BackupRetentionDays == 100 && migrated.DefaultScrollbar && migrated.HighlightColors.Count == 7 && migrated.DoubleClickAction == "roll" && migrated.SearchDesktop && migrated.SearchContent && migrated.SearchBarExpanded, "settings migration keeps new defaults");
            Check(migrated.ZoomMinFontSize == 5 && migrated.ZoomMaxFontSize == 150, "legacy settings receive integer zoom font limits");
            var zoomRoundTrip = Json.Read<Settings>(Json.Bytes(new Settings { ZoomMinFontSize = 9, ZoomMaxFontSize = 80 }));
            Check(zoomRoundTrip.ZoomMinFontSize == 9 && zoomRoundTrip.ZoomMaxFontSize == 80, "integer zoom font limits persist in settings JSON");
            var decimalZoom = new Settings { ZoomMinFontSize = 9.5, ZoomMaxFontSize = 150.4 }; decimalZoom.Normalize();
            Check(decimalZoom.ZoomMinFontSize == 10 && decimalZoom.ZoomMaxFontSize == 150, "legacy decimal zoom limits normalize to integers");
            var defaultFont = new Settings { DefaultFontName = "", DefaultFontSize = 10.6 }; defaultFont.Normalize();
            Check(defaultFont.DefaultFontName == "Verdana" && defaultFont.DefaultFontSize == 11, "new note default font normalizes to a name and integer pixels");
            var freshSettings = new Settings(); freshSettings.Normalize();
            Check(freshSettings.DefaultFontSize == 12 && freshSettings.DefaultScrollbar, "new settings default to 12px font and scroll mode enabled");
            var legacyScroll = new Settings { Version = 5 }; legacyScroll.Normalize();
            Check(legacyScroll.DefaultScrollbar && legacyScroll.Version == 6, "legacy settings gain scroll mode default without losing other values");
            var defaultFontRoundTrip = Json.Read<Settings>(Json.Bytes(new Settings { DefaultFontName = "Consolas", DefaultFontSize = 16 }));
            Check(defaultFontRoundTrip.DefaultFontName == "Consolas" && defaultFontRoundTrip.DefaultFontSize == 16, "new note default font persists in settings JSON");
            var nonRolling = new Settings { Version = 0, DoubleClickRoll = false }; nonRolling.Normalize();
            Check(nonRolling.DoubleClickAction == "none", "legacy double-click preference migrates");
            var dataPath = Path.Combine(Path.GetTempPath(), "deskpins-data-location");
            Check(DataLocation.Same(dataPath + "\\", dataPath) && DataLocation.Resolve(dataPath) == Path.GetFullPath(dataPath), "data directory resolution and comparison");
            var pointerFile = Path.Combine(Path.GetTempPath(), "deskpins-pointer-" + Guid.NewGuid().ToString("N") + ".txt");
            var customData = Path.Combine(Path.GetTempPath(), "deskpins-custom-data");
            DataLocation.SetCustom(customData, pointerFile);
            Check(File.Exists(pointerFile) && DataLocation.Resolve(null, pointerFile) == Path.GetFullPath(customData), "custom data directory pointer round trip");
            DataLocation.SetCustom(DataLocation.DefaultDirectory, pointerFile);
            Check(!File.Exists(pointerFile), "returning to default data directory clears pointer");
            var gesture = (System.Windows.Input.KeyGesture)new System.Windows.Input.KeyGestureConverter().ConvertFromString("Ctrl+Alt+Win+Shift+K");
            Check(gesture.Key == System.Windows.Input.Key.K && gesture.Modifiers == (System.Windows.Input.ModifierKeys.Control | System.Windows.Input.ModifierKeys.Alt | System.Windows.Input.ModifierKeys.Windows | System.Windows.Input.ModifierKeys.Shift), "Win modifier shortcut parses");
        }
        private static System.Windows.Controls.ContextMenu LinkMenu(TextEditor editor, AppHost host)
        {
            var type = typeof(TextEditor).Assembly.GetType("DeskPins.App.TextContextMenu");
            return (System.Windows.Controls.ContextMenu)type.GetMethod("Build", System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Static).Invoke(null, new object[] { editor, host, new Action<string>(a => { }), new Action(() => { }) });
        }
        private static void LinkTests(AppHost host)
        {
            Check(LinkPolicy.NormalizeScheme(" AKI-UE-Workbench:// ") == "aki-ue-workbench", "link scheme normalization strips suffix and case");
            var schemes = LinkPolicy.ParseSchemes("aki-ue-workbench; custom.app, aki-ue-workbench://");
            Check(schemes.Count == 2 && schemes.Contains("aki-ue-workbench") && schemes.Contains("custom.app"), "custom link schemes parse separators and deduplicate");
            Check(LinkPolicy.FindInvalidScheme("bad$scheme") == "bad$scheme" && LinkPolicy.FindInvalidScheme("http; aki-ue-workbench") == null, "invalid link scheme is reported");
            Uri customUri;
            Check(Uri.TryCreate("aki-ue-workbench://open?view=assets&project=1", UriKind.Absolute, out customUri) && customUri.Scheme == "aki-ue-workbench", "custom protocol parses as absolute Uri");
            Check(!LinkPolicy.IsAllowed(customUri, null) && LinkPolicy.IsAllowed(customUri, schemes) && LinkPolicy.IsAllowed(new Uri("https://example.com"), null), "link allowlist keeps builtins and requires custom protocols to be configured");
            var migrated = new Settings { CustomLinkSchemes = new System.Collections.Generic.List<string> { " AKI-UE-Workbench:// ", "http", "bad scheme" } };
            migrated.Normalize();
            Check(migrated.CustomLinkSchemes.SequenceEqual(new[] { "aki-ue-workbench", "http" }), "settings normalize custom link schemes");
            var roundTrip = Json.Read<Settings>(Json.Bytes(migrated));
            Check(roundTrip.CustomLinkSchemes.SequenceEqual(new[] { "aki-ue-workbench", "http" }), "custom link schemes persist in settings JSON");

            var linkDocument = MarkdownRenderer.ToFlowDocument("[工作台](aki-ue-workbench://open?view=assets&project=1)", 12, new FontFamily("Verdana"));
            var markdownLink = Descendants(linkDocument).OfType<Hyperlink>().Single();
            Check(markdownLink.NavigateUri != null && markdownLink.NavigateUri.OriginalString == "aki-ue-workbench://open?view=assets&project=1" && object.Equals(markdownLink.ToolTip, "aki-ue-workbench://open?view=assets&project=1"), "markdown keeps custom protocol target and tooltip");

            Check(LinkPolicy.FindAutoLink("打开 aki-ue-workbench://open?view=assets&project=1 查看", 8) == "aki-ue-workbench://open?view=assets&project=1", "plain text auto link recognizes custom protocol");
            Check(LinkPolicy.FindAutoLink("打开 https://example.com/x 查看", 5) == "https://example.com/x", "plain text auto link keeps builtin protocols");
            Check(LinkPolicy.FindAutoLink("普通文本", 1) == null, "plain text without protocol is not a link");

            var editor = new TextEditor();
            var paragraph = new Paragraph();
            var linkRun = new Run("工作台");
            var hyperlink = new Hyperlink(linkRun) { NavigateUri = new Uri("aki-ue-workbench://open?view=assets&project=1"), ToolTip = "aki-ue-workbench://open?view=assets&project=1" };
            paragraph.Inlines.Add(hyperlink);
            editor.Document.Blocks.Clear(); editor.Document.Blocks.Add(paragraph);
            editor.CaretPosition = linkRun.ContentStart.GetPositionAtOffset(1);
            Check(editor.HyperlinkAtCaret == hyperlink && editor.LinkAtCaret != null && editor.LinkAtCaret.Address == "aki-ue-workbench://open?view=assets&project=1" && editor.LinkAtCaret.Hyperlink == hyperlink, "caret resolves hyperlink target address");

            editor.CustomLinkSchemes = new System.Collections.Generic.List<string> { "aki-ue-workbench" };
            Check(LinkPolicy.IsAllowed(editor.LinkAtCaret.Uri, editor.CustomLinkSchemes), "TextEditor custom schemes allow configured protocol");
            int linkEditedCount = 0; editor.LinkEdited += (s, e) => linkEditedCount++;
            editor.UpdateLink(hyperlink, "新名称", "aki-ue-workbench://open?view=files&project=2");
            Check(new TextRange(hyperlink.ContentStart, hyperlink.ContentEnd).Text == "新名称" && hyperlink.NavigateUri.OriginalString == "aki-ue-workbench://open?view=files&project=2", "editing link updates display text and address");
            Check(linkEditedCount == 1, "editing link notifies save pipeline");
            Throws(() => editor.UpdateLink(hyperlink, "无效", "not a link"), "editing link rejects invalid address");
            var persistEditor = new TextEditor();
            var persistParagraph = new Paragraph();
            var persistLink = new Hyperlink(new Run("持久链接")) { NavigateUri = new Uri("aki-ue-workbench://open?view=assets&project=1"), ToolTip = "aki-ue-workbench://open?view=assets&project=1" };
            persistParagraph.Inlines.Add(persistLink);
            persistEditor.Document.Blocks.Clear(); persistEditor.Document.Blocks.Add(persistParagraph);
            var persistNote = new Note { FontName = "Verdana", FontSize = 12 };
            persistEditor.Write(persistNote);
            var reloadedEditor = new TextEditor(); reloadedEditor.Read(persistNote);
            var reloadedLink = Descendants(reloadedEditor.Document).OfType<Hyperlink>().SingleOrDefault();
            Check(reloadedLink != null && reloadedLink.NavigateUri != null && reloadedLink.NavigateUri.OriginalString == "aki-ue-workbench://open?view=assets&project=1", "hyperlink custom protocol persists through RTF");
            editor.RemoveLink(hyperlink);
            Check(Descendants(editor.Document).OfType<Hyperlink>().Count() == 0 && new TextRange(editor.Document.ContentStart, editor.Document.ContentEnd).Text.Contains("新名称"), "removing link keeps display text");
            Check(linkEditedCount == 2, "removing link notifies save pipeline");

            var plainEditor = new TextEditor();
            var plainRun = new Run("打开 aki-ue-workbench://open?view=assets&project=1 查看");
            var plainParagraph = new Paragraph(plainRun);
            plainEditor.Document.Blocks.Clear(); plainEditor.Document.Blocks.Add(plainParagraph);
            plainEditor.CaretPosition = plainRun.ContentStart.GetPositionAtOffset(8);
            Check(plainEditor.LinkAtCaret != null && plainEditor.LinkAtCaret.Address == "aki-ue-workbench://open?view=assets&project=1" && plainEditor.LinkAtCaret.Hyperlink == null, "caret resolves plain text custom protocol link");

            var insertEditor = new TextEditor();
            var insertRun = new Run("链接文字");
            var insertParagraph = new Paragraph(insertRun);
            insertEditor.Document.Blocks.Clear(); insertEditor.Document.Blocks.Add(insertParagraph);
            insertEditor.Selection.Select(insertRun.ContentStart, insertRun.ContentEnd);
            var insertedLink = insertEditor.InsertLink("链接文字", "https://example.com/path");
            var insertedHyperlink = Descendants(insertEditor.Document).OfType<Hyperlink>().SingleOrDefault();
            Check(insertedLink != null && insertedLink == insertedHyperlink && insertEditor.PlainText == "链接文字" && insertedHyperlink.NavigateUri.OriginalString == "https://example.com/path", "insert link on selected text keeps selection as display text");
            var emptyEditor = new TextEditor();
            var emptyParagraph = new Paragraph();
            emptyEditor.Document.Blocks.Clear(); emptyEditor.Document.Blocks.Add(emptyParagraph);
            emptyEditor.CaretPosition = emptyParagraph.ContentStart;
            emptyEditor.InsertLink("", "aki-ue-workbench://open?view=assets&project=1");
            var emptyLink = Descendants(emptyEditor.Document).OfType<Hyperlink>().Single();
            Check(emptyEditor.PlainText == "aki-ue-workbench://open?view=assets&project=1" && emptyLink.NavigateUri.OriginalString == "aki-ue-workbench://open?view=assets&project=1", "insert link without selection uses address as display text");

            var dialog = new LinkEditorWindow("标签", "https://example.com");
            Field<System.Windows.Controls.TextBox>(dialog, "labelBox").Text = "新文字";
            Field<System.Windows.Controls.TextBox>(dialog, "addressBox").Text = "not a link";
            Check(!dialog.ApplyChanges() && Field<System.Windows.Controls.TextBlock>(dialog, "errorText").Text == Ui.Text("链接地址无效。"), "link editor dialog rejects invalid address");
            Field<System.Windows.Controls.TextBox>(dialog, "addressBox").Text = "aki-ue-workbench://open?view=assets&project=1";
            Check(dialog.ApplyChanges() && dialog.LinkLabel == "新文字" && dialog.LinkAddress == "aki-ue-workbench://open?view=assets&project=1", "link editor dialog accepts custom protocol address");

            var menuEditor = new TextEditor();
            var menuParagraph = new Paragraph();
            var menuRun = new Run("工作台");
            var menuLink = new Hyperlink(menuRun) { NavigateUri = new Uri("aki-ue-workbench://open?view=assets&project=1") };
            menuParagraph.Inlines.Add(menuLink);
            menuEditor.Document.Blocks.Clear(); menuEditor.Document.Blocks.Add(menuParagraph);
            menuEditor.CaretPosition = menuRun.ContentStart.GetPositionAtOffset(1);
            var menu = LinkMenu(menuEditor, host);
            var editItem = MenuItems(menu.Items).Single(m => m.Header.ToString() == Ui.Text("编辑链接…"));
            var removeItem = MenuItems(menu.Items).Single(m => m.Header.ToString() == Ui.Text("移除链接"));
            Check(editItem.IsEnabled && removeItem.IsEnabled, "link context menu enables edit and remove inside a link");
            removeItem.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.MenuItem.ClickEvent));
            Check(Descendants(menuEditor.Document).OfType<Hyperlink>().Count() == 0 && new TextRange(menuEditor.Document.ContentStart, menuEditor.Document.ContentEnd).Text.Contains("工作台"), "link context menu remove keeps display text");
            var plainMenuEditor = new TextEditor();
            plainMenuEditor.Document.Blocks.Clear(); plainMenuEditor.Document.Blocks.Add(new Paragraph(new Run("plain")));
            var plainMenu = LinkMenu(plainMenuEditor, host);
            Check(!MenuItems(plainMenu.Items).Single(m => m.Header.ToString() == Ui.Text("编辑链接…")).IsEnabled && !MenuItems(plainMenu.Items).Single(m => m.Header.ToString() == Ui.Text("移除链接")).IsEnabled, "link context menu disables actions outside links");
        }

        private static void AttachCases(AppHost host)
        {
            var attached = host.Library.Create(); attached.Title = "Attached active"; attached.Attachment = new Attachment { TitlePattern = "Doc*", ClassPattern = "Editor" }; host.Library.Save(attached);
            var updateAttachmentVisibility = typeof(AppHost).GetMethod("UpdateAttachmentVisibility", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance);
            var fakeWindows = new System.Collections.Generic.List<WindowInfo> { new WindowInfo { Handle = (IntPtr)424242, Title = "Doc 1", Class = "Editor" } };
            updateAttachmentVisibility.Invoke(host, new object[] { fakeWindows, (IntPtr)424242 });
            Check(host.IsAttachmentVisible(attached), "attached note is visible while target window is active");
            updateAttachmentVisibility.Invoke(host, new object[] { fakeWindows, (IntPtr)525252 });
            Check(!host.IsAttachmentVisible(attached), "attached note hides when target window is inactive");
            updateAttachmentVisibility.Invoke(host, new object[] { fakeWindows, (IntPtr)424242 });
            Check(host.IsAttachmentVisible(attached), "attached note returns when target window activates again");
            updateAttachmentVisibility.Invoke(host, new object[] { new System.Collections.Generic.List<WindowInfo>(), (IntPtr)424242 });
            Check(!host.IsAttachmentVisible(attached), "attached note hides when target window is minimized or closed");
            updateAttachmentVisibility.Invoke(host, new object[] { fakeWindows, (IntPtr)424242 });
            Field<System.Collections.Generic.HashSet<string>>(host, "attachedVisible").Add(attached.Id);
            host.Sync();
            var attachedWindow = host.Windows[attached.Id];
            var attachedMenu = (System.Windows.Controls.ContextMenu)typeof(NoteWindow).GetMethod("Menu", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance).Invoke(attachedWindow, null);
            var detachItem = MenuItems(attachedMenu.Items).FirstOrDefault(m => m.Header.ToString() == "Detach");
            Check(detachItem != null && detachItem.IsEnabled && !MenuItems(attachedMenu.Items).Any(m => m.Header.ToString() == Ui.Text("修改附着 / 分离…")), "attached note context menu exposes direct Detach");
            detachItem.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.MenuItem.ClickEvent));
            Check(attached.Attachment == null, "direct Detach menu clears attachment without opening the attach dialog");
            attachedWindow.CloseInternal(false); host.Windows.Remove(attached.Id); host.Library.Delete(attached); host.Sync();
            var probeWindow = new Window { Width = 10, Height = 10, Left = -10000, Top = -10000, ShowInTaskbar = false, ShowActivated = false };
            probeWindow.Show(); var probeHandle = new WindowInteropHelper(probeWindow).Handle;
            Check(host.OwnsWindow(probeHandle), "OwnsWindow recognizes any window of the current process");
            probeWindow.Close();
        }

        private static void TabGroupCases(string dir)
        {
            using (var h = new AppHost(Path.Combine(dir, "tabgroup"), true))
            {
                var stackA = new NoteStack { Name = "Stack A", Expanded = true };
                var stackB = new NoteStack { Name = "Stack B", Expanded = true };
                h.Library.Catalog.Stacks.Add(stackA); h.Library.Catalog.Stacks.Add(stackB); h.Library.SaveCatalog();
                var a = h.Library.Create(); a.Title = "Tab A"; a.PlainText = "A"; a.Body = new byte[0]; a.StackId = stackA.Id; h.Library.Save(a);
                var b = h.Library.Create(); b.Title = "Tab B"; b.PlainText = "B"; b.Body = new byte[0]; b.StackId = stackB.Id; h.Library.Save(b);
                var c = h.Library.Create(); c.Title = "Tab C"; c.PlainText = "C"; c.Body = new byte[0]; h.Library.Save(c);
                h.Sync();
                var aw = h.Windows[a.Id];
                h.CreateTabGroup(new[] { a, b });
                Check(a.TabGroupId != "" && a.TabGroupId == b.TabGroupId && a.TabOrder == 0 && b.TabOrder == 1, "tab group assigns group id and order");
                Check(a.StackId == stackA.Id && b.StackId == stackA.Id, "tab group inherits primary note stack attribution");
                h.Sync();
                Check(h.Windows.ContainsKey(a.Id) && !h.Windows.ContainsKey(b.Id), "tab group shows only the active tab window");
                Check(ReferenceEquals(aw, h.Windows[a.Id]), "tab group keeps active note window");
                var tabBar = Field<Border>(aw, "tabBar"); var tabStrip = Field<StackPanel>(aw, "tabStrip");
                var caption = Field<TextBlock>(aw, "caption");
                Check(tabBar.Visibility == Visibility.Visible && tabStrip.Children.Count == 2 && caption.Visibility == Visibility.Collapsed, "grouped note places tab strip on the title bar");
                var activeTabColor = ((SolidColorBrush)((Border)tabStrip.Children[0]).Background).Color;
                var inactiveTabColor = ((SolidColorBrush)((Border)tabStrip.Children[1]).Background).Color;
                Check(activeTabColor != ((SolidColorBrush)Ui.Brush(a.Color)).Color && activeTabColor.A > 0, "selected tab uses the title color family instead of note yellow");
                Check(inactiveTabColor != activeTabColor && inactiveTabColor.A > 0, "unselected tab has a distinct dark title-family background");
                aw.ToggleRoll();
                Check(aw.Note.Rolled && tabBar.Visibility == Visibility.Visible && caption.Visibility == Visibility.Collapsed, "rolled grouped note keeps tab strip in the title bar");
                aw.ToggleRoll();
                Check(!aw.Note.Rolled && tabBar.Visibility == Visibility.Visible, "unrolled grouped note restores tab strip");
                h.ActivateGroupTab(a, b.Id);
                Check(h.ActiveGroupTabId(a.TabGroupId) == b.Id && h.Windows.ContainsKey(b.Id) && !h.Windows.ContainsKey(a.Id), "activating group tab switches active note window");
                var bw = h.Windows[b.Id];
                Check(b.Left == aw.Left && b.Top == aw.Top && b.Width == aw.Width, "tab switch keeps group window geometry");
                h.ActivateGroupTab(b, a.Id);
                Check(ReferenceEquals(aw, h.Windows[a.Id]), "switching tab back reuses cached group window");
                b.StackId = stackB.Id; h.Library.Save(b);
                h.MoveTabRelativeTo(b.Id, a.Id, false);
                Check(b.TabOrder == 0 && a.TabOrder == 1 && a.StackId == stackB.Id && b.StackId == stackB.Id, "reordering tab to front changes primary and restacks group");
                h.AddNoteToGroup(c, b);
                Check(c.TabGroupId == b.TabGroupId && c.TabOrder == 1 && a.TabOrder == 2 && c.StackId == stackB.Id, "adding note to group appends tab and follows primary stack");
                h.DetachGroupTab(c.Id, null);
                Check(c.TabGroupId == "" && c.TabOrder == 0 && b.TabOrder == 0 && a.TabOrder == 1 && b.TabGroupId == a.TabGroupId, "detaching tab removes it and normalizes remaining order");
                h.DetachGroupTab(b.Id, null);
                Check(b.TabGroupId == "" && a.TabGroupId == "", "detaching leaving one member dissolves tab group");
                h.CreateTabGroup(new[] { a, c });
                h.MoveTabRelativeTo(b.Id, a.Id, true);
                Check(b.TabGroupId == a.TabGroupId && b.TabOrder == 1 && c.TabOrder == 2 && b.StackId == a.StackId, "merging a tab into a group inserts at drop position");
                Check(h.ActiveGroupTabId(a.TabGroupId) == a.Id && h.Windows.ContainsKey(a.Id) && !h.Windows.ContainsKey(b.Id), "merging preserves target active tab window geometry");
                Check(a.Left == aw.Left && a.Top == aw.Top && a.Width == aw.Width, "merging into group keeps target note bounds");
                Check(h.Library.Notes.Values.Count(n => n.StackId == stackB.Id) >= 3, "grouped tabs are attributed to primary note stack");
                h.Sync();
                var menu = (System.Windows.Controls.ContextMenu)typeof(NoteWindow).GetMethod("Menu", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance).Invoke(h.Windows[a.Id], null);
                Check(MenuItems(menu.Items).Any(m => m.Header.ToString() == Ui.Text("标签组")), "note menu exposes tab group actions");
                    var d = h.Library.Create(); d.Title = "Tab D"; d.PlainText = "D"; d.Body = new byte[0]; d.StackId = stackA.Id; h.Library.Save(d); h.Sync();
                h.MergeNoteInto(d, b);
                Check(d.TabGroupId == a.TabGroupId && d.TabOrder == 2 && c.TabOrder == 3 && d.StackId == stackB.Id, "dragging note into a title bar merges after target and follows primary stack");
                var e = h.Library.Create(); e.Title = "Tab E"; e.PlainText = "E"; e.Body = new byte[0]; e.Left = 120; e.Top = 130; e.Width = 333; e.Height = 222; e.ExpandedHeight = 222; h.Library.Save(e);
                var f = h.Library.Create(); f.Title = "Tab F"; f.PlainText = "F"; f.Body = new byte[0]; f.Left = 500; f.Top = 510; f.Width = 240; f.Height = 180; f.ExpandedHeight = 180; h.Library.Save(f);
                var g = h.Library.Create(); g.Title = "Tab G"; g.PlainText = "G"; g.Body = new byte[0]; h.Library.Save(g);
                h.Sync();
                h.CreateTabGroup(new[] { e, f });
                Check(h.ActiveGroupTabId(e.TabGroupId) == e.Id, "new tab group keeps the first visible note active");
                h.DetachGroupTab(e.Id, null);
                Check(f.TabGroupId == "" && f.Width == 333 && f.Height == 222 && f.Left == 120 && f.Top == 130, "detaching the active tab keeps the remaining group window geometry");
                h.Sync();
                h.CreateTabGroup(new[] { f, g });
                h.MoveTabRelativeTo(f.Id, e.Id, true);
                Check(g.TabGroupId == "" && g.Width == 333 && g.Height == 222 && g.Left == 120 && g.Top == 130, "moving the active tab out keeps the original group window geometry");
                foreach (var note in new[] { a, b, c, d, e, f, g }) if (h.Library.Notes.ContainsKey(note.Id)) h.Library.Delete(note);
                h.Sync();
            }
        }

        private static void BackupRetentionTests(string dir)
        {
            string folder = Path.Combine(dir, "backup-retention"); Directory.CreateDirectory(folder);
            var now = new DateTime(2026, 12, 16, 0, 0, 0, DateTimeKind.Utc);
            string oldAuto = Path.Combine(folder, "DeskPins-20260101-010101.db");
            string recentAuto = Path.Combine(folder, "DeskPins-20261215-010101.db");
            string oldSafety = Path.Combine(folder, "DeskPins-20260101-010101-before-recovery.db");
            string oldOther = Path.Combine(folder, "other.db");
            foreach (var file in new[] { oldAuto, recentAuto, oldSafety, oldOther }) File.WriteAllText(file, "x");
            File.SetLastWriteTimeUtc(oldAuto, now.AddDays(-101)); File.SetLastWriteTimeUtc(recentAuto, now.AddDays(-99));
            File.SetLastWriteTimeUtc(oldSafety, now.AddDays(-200)); File.SetLastWriteTimeUtc(oldOther, now.AddDays(-200));
            Check(AppHost.PruneAutomaticBackups(folder, 0, now) == 0 && File.Exists(oldAuto), "backup retention zero keeps all automatic backups");
            Check(AppHost.PruneAutomaticBackups(folder, 100, now) == 1 && !File.Exists(oldAuto) && File.Exists(recentAuto), "backup retention removes expired automatic backups");
            Check(File.Exists(oldSafety) && File.Exists(oldOther), "backup retention keeps non-automatic files");
            var retentionSettings = new Settings { Version = 0 }; retentionSettings.Normalize();
            Check(retentionSettings.Version == 6 && retentionSettings.BackupRetentionDays == 100 && retentionSettings.DefaultScrollbar, "settings migration adds default backup retention");
            var retentionRoundTrip = Json.Read<Settings>(Json.Bytes(new Settings { BackupRetentionDays = 42 })); retentionRoundTrip.Normalize();
            Check(retentionRoundTrip.BackupRetentionDays == 42, "backup retention days persist in settings JSON");
        }

        private static void SoloCases(string dir)
        {
            using (var h = new AppHost(Path.Combine(dir, "solo"), true))
            {
                var a = h.Library.Create(); a.Title = "Solo A"; a.PlainText = "A"; a.Body = new byte[0]; h.Library.Save(a);
                var b = h.Library.Create(); b.Title = "Solo B"; b.PlainText = "B"; b.Body = new byte[0]; h.Library.Save(b);
                h.Sync();
                var aw = h.Windows[a.Id];
                Check(h.Windows.ContainsKey(b.Id), "solo setup shows both notes");
                h.Solo(a);
                Check(h.SoloId == a.Id && h.Windows.ContainsKey(a.Id) && !h.Windows.ContainsKey(b.Id), "solo hides other notes");
                var badge = Field<Border>(aw, "soloBadge");
                var frame = Field<Border>(aw, "frame");
                Check(badge.Visibility == Visibility.Visible && (SystemParameters.HighContrast || frame.BorderBrush == Ui.Brush(UiTheme.SoloColor)) && frame.BorderThickness.Left == 2, "solo note shows badge and accent border");
                aw.Run("solo");
                Check(h.SoloId == "" && h.Windows.ContainsKey(a.Id) && h.Windows.ContainsKey(b.Id), "solo action toggles back and restores other notes");
                Check(badge.Visibility == Visibility.Collapsed && frame.BorderThickness.Left == 1, "solo style clears when solo ends");
                h.Solo(a);
                Check(h.SoloId == a.Id && !h.Windows.ContainsKey(b.Id), "solo re-enables for close test");
                h.Library.Move(a, NoteState.Closed); h.Sync();
                Check(h.SoloId == "" && h.Windows.ContainsKey(b.Id), "closing the solo note leaves solo mode and restores others");
            }
        }

        private static void GhostCases(string dir)
        {
            using (var h = new AppHost(Path.Combine(dir, "ghost"), true))
            {
                var n = h.Library.Create(); n.Title = "Ghost note"; n.PlainText = "ghost"; n.Body = new byte[0]; n.Ghost = true; n.Left = 100; n.Top = 100; n.Width = 220; n.Height = 160; h.Library.Save(n); h.Sync();
                var w = h.Windows[n.Id];
                w.Show();
                var handle = new WindowInteropHelper(w).Handle;
                NativeWindowRect rect; GetWindowRect(handle, out rect);
                Check(Native.IsTitleBarPoint(w, rect.Left + 40, rect.Top + 6, NoteWindow.TitleBarHeight), "ghost title bar point is recognized as interactive");
                Check(!Native.IsTitleBarPoint(w, rect.Left + 40, rect.Top + 80, NoteWindow.TitleBarHeight), "ghost body point is recognized as click-through");
                var setGhostStyle = typeof(NoteWindow).GetMethod("SetGhostStyle", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance);
                setGhostStyle.Invoke(w, new object[] { false });
                Check((GetWindowLongPtr(handle, -20).ToInt64() & 0x20L) != 0, "ghost note body enables click-through window style");
                setGhostStyle.Invoke(w, new object[] { true });
                Check((GetWindowLongPtr(handle, -20).ToInt64() & 0x20L) == 0, "ghost note title bar disables click-through window style");
                setGhostStyle.Invoke(w, new object[] { false });
                w.Toggle("ghost");
                Check((GetWindowLongPtr(handle, -20).ToInt64() & 0x20L) == 0, "turning off ghost clears click-through window style");
                Check((GetWindowLongPtr(handle, -20).ToInt64() & 0x80000L) != 0, "ghost note keeps layered transparency");
                w.CloseInternal(false);
                h.Windows.Remove(n.Id); h.Library.Delete(n); h.Sync();
            }
        }

        private static void LazyContentGuardCase(AppHost host)
        {
            var guardNote = host.Library.Create(); guardNote.PlainText = "keep content"; guardNote.Body = Encoding.UTF8.GetBytes(@"{\rtf1 keep content}"); host.Library.Save(guardNote); host.Sync();
            var guardWindow = host.Windows[guardNote.Id];
            guardWindow.TextEditor.Document.Blocks.Clear(); guardWindow.TextEditor.Document.Blocks.Add(new Paragraph(new Run("")));
            var flags = System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance;
            typeof(NoteWindow).GetField("contentLoaded", flags).SetValue(guardWindow, false);
            typeof(NoteWindow).GetField("dirty", flags).SetValue(guardWindow, true);
            guardWindow.Flush();
            host.Library.Load(guardNote);
            Check(guardNote.PlainText != null && guardNote.PlainText.Contains("keep content"), "lazy content flush never overwrites note body before load completes");
            guardWindow.CloseInternal(false); host.Windows.Remove(guardNote.Id); host.Library.Delete(guardNote); host.Sync();
        }

        private static void MenuCases()
        {
            var submenu = Ui.Sub("父菜单", Ui.Item("子项", () => { }));
            submenu.ApplyTemplate();
            var popup = submenu.Template == null ? null : submenu.Template.FindName("PART_Popup", submenu) as System.Windows.Controls.Primitives.Popup;
            Check(popup != null, "submenu template exposes popup");
            if (popup != null)
            {
                popup.HorizontalOffset = -2;
                submenu.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.MenuItem.SubmenuOpenedEvent, submenu));
                Check(popup.HorizontalOffset == 0, "submenu open removes horizontal gap to parent menu");
            }
        }

        private static void UiTests(string dir)
        {
            System.Windows.Media.RenderOptions.ProcessRenderMode = System.Windows.Interop.RenderMode.SoftwareOnly;
            var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown }; MarkdownTests(); RestoreSafetyTests(dir); var visual = new System.Windows.Media.DrawingVisual(); using (var dc = visual.RenderOpen()) dc.DrawRectangle(System.Windows.Media.Brushes.Yellow, null, new Rect(0, 0, 10, 10)); var target = new System.Windows.Media.Imaging.RenderTargetBitmap(10, 10, 96, 96, System.Windows.Media.PixelFormats.Pbgra32); target.Render(visual); byte[] rendered = new byte[400]; target.CopyPixels(rendered, 40, 0); bool rasterAvailable = rendered.Any(b => b != 0); if (rasterAvailable) Check(true, "WPF pixel rendering"); else Console.WriteLine("SKIP WPF visual pixels: graphics capture unavailable in this environment"); using (var host = new AppHost(Path.Combine(dir, "ui"), true))
            {
                var n = host.Library.Create(); n.PlainText = "WPF 编辑器\n☐ item"; n.Body = new byte[0]; host.Library.Save(n); host.Sync(); var w = host.Windows[n.Id]; Check(w.TextEditor != null, "WPF text window created"); w.TextEditor.SelectAll(); w.TextEditor.Format("bold"); w.Flush(); Check(n.Body.Length > 30 && n.PlainText.Contains("WPF"), "WPF RTF serialization"); var editor = new TextEditor(); editor.Read(n); Check(new System.Windows.Documents.TextRange(editor.Document.ContentStart, editor.Document.ContentEnd).Text.Contains("WPF"), "WPF RTF reload");
                host.Library.Catalog.Settings.ZoomMinFontSize = 12; host.Library.Catalog.Settings.ZoomMaxFontSize = 14;
                w.TextEditor.Focus(); var zoomFocus = System.Windows.Input.Keyboard.FocusedElement; w.Zoom(-120);
                var zoomTip = Descendants((DependencyObject)w.Content).OfType<System.Windows.Controls.Border>().Single(b => object.Equals(b.Tag, "FontSizeTip"));
                var zoomTipText = Descendants(zoomTip).OfType<System.Windows.Controls.TextBlock>().Single(t => object.Equals(t.Tag, "FontSizeTipText"));
                Check(zoomTip.Visibility == Visibility.Visible && zoomTipText.Text == Ui.Text("字号：") + "12 px", "Ctrl wheel zoom enforces minimum size and shows integer pixels");
                Check(!zoomTip.Focusable && !zoomTip.IsHitTestVisible && System.Windows.Input.Keyboard.FocusedElement == zoomFocus, "font size tip does not steal focus or mouse input");
                w.Zoom(120); w.Zoom(120); Check(zoomTipText.Text == Ui.Text("字号：") + "14 px", "Ctrl wheel zoom enforces maximum size and refreshes tip");
                Layout(w, 320, 240, "note-font-size-tip");
                var zoomTipDelay = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromMilliseconds(1500) }; var zoomTipFrame = new System.Windows.Threading.DispatcherFrame();
                zoomTipDelay.Tick += (s, e) => { zoomTipDelay.Stop(); zoomTipFrame.Continue = false; }; zoomTipDelay.Start(); System.Windows.Threading.Dispatcher.PushFrame(zoomTipFrame);
                Check(zoomTip.Visibility == Visibility.Collapsed, "font size tip hides automatically");
                host.Library.Catalog.Settings.ZoomMinFontSize = 5; host.Library.Catalog.Settings.ZoomMaxFontSize = 150;
                var mixed = new TextEditor(); var mixedParagraph = new System.Windows.Documents.Paragraph();
                var small = new System.Windows.Documents.Run("small") { FontSize = 12 }; var large = new System.Windows.Documents.Run("large") { FontSize = 24 };
                mixedParagraph.Inlines.Add(small); mixedParagraph.Inlines.Add(large); mixed.Document.Blocks.Clear(); mixed.Document.Blocks.Add(mixedParagraph);
                mixed.Selection.Select(small.ContentStart, small.ContentEnd); var scaled = mixed.Scale(1, 1, 200);
                Check(small.FontSize == 13 && large.FontSize == 24 && scaled.Item1 == 13 && scaled.Item1 == scaled.Item2, "selected text grows by one pixel and leaves other sizes unchanged");
                mixed.Selection.Select(mixed.Document.ContentStart, mixed.Document.ContentStart); scaled = mixed.Scale(1, 1, 200);
                Check(small.FontSize == 14 && large.FontSize == 25 && scaled.Item1 == 14 && scaled.Item2 == 25, "mixed font sizes grow independently by one pixel");
                mixed.IsReadOnly = true; scaled = mixed.Scale(1, 1, 200); Check(scaled.Item1 == 14 && scaled.Item2 == 25 && small.FontSize == 14 && large.FontSize == 25, "read-only zoom reports actual sizes without changing content"); mixed.IsReadOnly = false;
                mixed.Selection.Select(small.ContentStart, small.ContentEnd); scaled = mixed.Scale(-1, 14, 14);
                Check(scaled.Item1 == 14 && small.FontSize == 14 && large.FontSize == 25, "zoom enforces integer pixel minimum on selected text");
                mixed.Selection.Select(large.ContentStart, large.ContentEnd); scaled = mixed.Scale(1, 25, 25);
                Check(scaled.Item2 == 25 && large.FontSize == 25 && small.FontSize == 14, "zoom enforces integer pixel maximum on selected text");
                mixed.Selection.Select(small.ContentStart, small.ContentEnd); scaled = mixed.Scale(-1, 1, 200);
                Check(scaled.Item1 == 13 && small.FontSize == 13 && large.FontSize == 25, "zoom shrinks selected text by exactly one pixel");
                var directionEditor = new TextEditor(); directionEditor.Document.Blocks.Clear();
                var directionFirst = new System.Windows.Documents.Paragraph(new System.Windows.Documents.Run("first line"));
                var directionSecond = new System.Windows.Documents.Paragraph(new System.Windows.Documents.Run("second line"));
                directionEditor.Document.Blocks.Add(directionFirst); directionEditor.Document.Blocks.Add(directionSecond);
                directionEditor.ToggleDirection();
                Check(directionEditor.Document.FlowDirection == FlowDirection.RightToLeft && directionFirst.FlowDirection == FlowDirection.RightToLeft && directionSecond.FlowDirection == FlowDirection.RightToLeft, "direction toggle applies right-to-left to whole document");
                directionEditor.CaretPosition = directionSecond.ContentStart; directionEditor.ToggleDirection();
                Check(directionEditor.Document.FlowDirection == FlowDirection.LeftToRight && directionFirst.FlowDirection == FlowDirection.LeftToRight && directionSecond.FlowDirection == FlowDirection.LeftToRight, "second direction toggle restores whole document left-to-right");
                directionEditor.Selection.Select(directionFirst.ContentStart, directionFirst.ContentEnd); directionEditor.ToggleDirection();
                Check(directionFirst.FlowDirection == FlowDirection.RightToLeft && directionSecond.FlowDirection == FlowDirection.LeftToRight, "direction toggle affects selected paragraph only");
                directionEditor.ToggleDirection();
                Check(directionFirst.FlowDirection == FlowDirection.LeftToRight && directionSecond.FlowDirection == FlowDirection.LeftToRight, "selected paragraph toggles back left-to-right");
                directionEditor.Selection.Select(directionEditor.Document.ContentStart, directionEditor.Document.ContentStart); directionEditor.ToggleDirection();
                Check(directionEditor.Document.FlowDirection == FlowDirection.RightToLeft && directionFirst.FlowDirection == FlowDirection.RightToLeft && directionSecond.FlowDirection == FlowDirection.RightToLeft, "collapsed caret direction toggle applies to all paragraphs");
                directionEditor.ToggleDirection();
                Check(directionEditor.Document.FlowDirection == FlowDirection.LeftToRight && directionFirst.FlowDirection == FlowDirection.LeftToRight && directionSecond.FlowDirection == FlowDirection.LeftToRight, "collapsed caret second direction toggle restores all paragraphs");
                w.TextEditor.Document.Blocks.Clear(); var tipParagraph = new System.Windows.Documents.Paragraph(); tipParagraph.Inlines.Add(new System.Windows.Documents.Run("small") { FontSize = 12 }); tipParagraph.Inlines.Add(new System.Windows.Documents.Run("large") { FontSize = 24 }); w.TextEditor.Document.Blocks.Add(tipParagraph); w.TextEditor.CaretPosition = w.TextEditor.Document.ContentStart;
                host.Library.Catalog.Settings.ZoomMinFontSize = 1; host.Library.Catalog.Settings.ZoomMaxFontSize = 200; w.Zoom(120);
                Check(zoomTipText.Text == Ui.Text("字号：") + "13–25 px", "mixed font size tip displays an integer pixel range");
                w.Flush(); var persistedMixed = new TextEditor(); persistedMixed.Read(n); persistedMixed.Find("small"); var persistedSmall = (double)persistedMixed.Selection.GetPropertyValue(System.Windows.Documents.TextElement.FontSizeProperty); persistedMixed.Find("large"); var persistedLarge = (double)persistedMixed.Selection.GetPropertyValue(System.Windows.Documents.TextElement.FontSizeProperty);
                Check(persistedSmall == 13 && persistedLarge == 25, "integer mixed pixel sizes survive RTF persistence");
                w.ToggleRoll(); Check(n.Rolled && w.Height == 24, "rolled window"); w.ToggleRoll(); Check(!n.Rolled, "unrolled window"); w.Toggle("lock"); Check(w.TextEditor.IsReadOnly, "content lock"); w.Toggle("lock");
                var secureFolder = new Folder { Name = "UI secure", Encrypted = true }; host.Library.Catalog.Folders.Add(secureFolder); host.Library.Unlock("ui-password");
                w.TextEditor.InsertText(" pending edit"); host.Library.Move(n, NoteState.Stored, secureFolder.Id); host.Sync();
                Check(!host.Windows.ContainsKey(n.Id) && n.Encrypted && n.Body == null, "moving live editor to encrypted store avoids stale flush");
                host.Library.Lock(); host.Library.Unlock("ui-password"); host.Library.Load(n); var secureEditor = new TextEditor(); secureEditor.Read(n); Check(new System.Windows.Documents.TextRange(secureEditor.Document.ContentStart, secureEditor.Document.ContentEnd).Text.Contains("pending edit"), "pending editor content persisted before encrypted move");
                host.Library.Move(n, NoteState.Desktop); host.Sync(); w = host.Windows[n.Id];
                w.TextEditor.InsertText(" before close"); host.Library.Move(n, NoteState.Closed); host.Sync(); host.Library.Load(n); Check(n.PlainText.Contains("before close"), "state change flushes pending desktop edits");
                host.Library.Move(n, NoteState.Desktop); host.Sync(); w = host.Windows[n.Id];
                var image = new ImageEditor(); image.Read(new byte[0]); var bytes = image.Bytes(); Check(bytes.Length > 0, "blank image PNG"); image.Transform("gray"); image.ResizeImage(40, 30); Check(image.Image.PixelWidth == 40 && image.Image.PixelHeight == 30, "WPF image resize"); byte[] rasterPixels = new byte[40 * 30 * 4]; image.Image.CopyPixels(rasterPixels, 40 * 4, 0); Check(rasterPixels.Any(b => b != 0), "GDI image preserves pixels without WPF rendering"); image.Undo(); Check(image.Image.PixelWidth == 250, "image undo");
                var result = host.Api.Execute("do new sticky API note"); Check(result.StartsWith("000"), "API create"); string id = result.Substring(result.IndexOf(": ") + 2); Check(host.Api.Execute("get desktop " + id + " text").Contains("API note"), "API read"); host.Api.Execute("set desktop " + id + " title Named"); Check(host.Library.Notes[id].Title == "Named", "API update"); host.Api.Execute("do desktop " + id + " delete"); host.Sync(); Check(!host.Library.Repository.LoadMetadata().Any(x => x.Id == id), "UI delete does not reinsert row");
                host.Api.Execute("do hideall"); host.Api.Execute("do hideall"); Check(host.Hidden, "hideall is idempotent"); host.Api.Execute("do showall"); host.Api.Execute("do showall"); Check(!host.Hidden, "showall is idempotent");
                var cacheWindow = host.Windows.Values.First(); var cacheId = cacheWindow.Note.Id;
                host.ToggleAll(); var cachedWindows = Field<System.Collections.Generic.Dictionary<string, NoteWindow>>(host, "hiddenWindows");
                Check(host.Hidden && host.Windows.Count == 0 && cachedWindows.ContainsKey(cacheId), "hiding all caches note windows outside the visible set");
                host.ToggleAll();
                Check(!host.Hidden && host.Windows.ContainsKey(cacheId) && ReferenceEquals(host.Windows[cacheId], cacheWindow), "showing all reuses cached note windows");
                host.ToggleAll(); host.Library.Move(host.Library.Notes[cacheId], NoteState.Closed); host.Sync();
                Check(!cachedWindows.ContainsKey(cacheId), "closing a note clears its cached window");
                host.Library.Move(host.Library.Notes[cacheId], NoteState.Desktop); host.Sync(); host.ToggleAll();
                var controlMessage = Native.RegisterWindowMessage(AppHost.ControlMessageName); Check(controlMessage != 0, "external control message registered");
                var controlHandle = Field<HwndSource>(host, "source").Handle;
                SendMessage(controlHandle, (int)controlMessage, IntPtr.Zero, new IntPtr(0x44504D31)); Check(Field<ManagerWindow>(host, "manager") == null, "external control requires toggle action");
                SendMessage(controlHandle, (int)controlMessage, (IntPtr)1, new IntPtr(0x44504D30)); Check(Field<ManagerWindow>(host, "manager") == null, "external control requires magic");
                SendMessage(controlHandle, (int)controlMessage, (IntPtr)1, new IntPtr(0x44504D31)); var controlManager = Field<ManagerWindow>(host, "manager");
                Check(controlManager != null && controlManager.IsVisible, "external control opens Manage notes");
                controlManager.Close(); Check(Field<ManagerWindow>(host, "manager") == null, "external control manager closes through the normal path");
                int controlNotesBefore = host.Library.Notes.Count;
                SendMessage(controlHandle, (int)controlMessage, (IntPtr)2, new IntPtr(0x44504D31));
                Check(host.Library.Notes.Count == controlNotesBefore + 1 && host.Library.Notes.Values.Any(x => x.State == NoteState.Desktop), "external control creates a new note");
                bool controlHiddenBefore = host.Hidden;
                SendMessage(controlHandle, (int)controlMessage, (IntPtr)3, new IntPtr(0x44504D31));
                Check(host.Hidden == !controlHiddenBefore, "external control toggles all notes");
                SendMessage(controlHandle, (int)controlMessage, (IntPtr)3, new IntPtr(0x44504D31));
                Check(host.Hidden == controlHiddenBefore, "external control toggles all notes back");
                SendMessage(controlHandle, (int)controlMessage, (IntPtr)2, new IntPtr(0x44504D30));
                Check(host.Library.Notes.Count == controlNotesBefore + 1, "external control new note requires magic");
                var activationReveal = host.Windows.Values.First(); activationReveal.Closed += (s, e) => host.ShowAllNotes();
                host.ToggleAll(); Check(host.Hidden && host.Windows.Count == 0, "bulk hide ignores reentrant activation reveal"); host.ToggleAll(); Check(!host.Hidden, "bulk show works after guarded hide");
                var transfer = Path.Combine(dir, "transfer.dpx"); host.Library.Catalog.Settings.TransferFile = transfer; var outbound = host.Library.Create(); outbound.PlainText = "transfer content"; host.Library.Save(outbound); host.TransferFile(outbound, false); byte[] originalTransfer = File.ReadAllBytes(transfer); int noteCount = host.Library.Notes.Count; host.ImportTransfer(); Check(host.Library.Notes.Count == noteCount + 1 && new FileInfo(transfer).Length == 0, "transfer consumes only after successful import"); AtomicFile.Write(transfer, originalTransfer); host.ImportTransfer(); Check(host.Library.Notes.Count == noteCount + 1, "transfer retry after interrupted consumption avoids duplicates");
                host.Api.Execute("do stickymenuadd test Extension"); var menu = new System.Windows.Controls.ContextMenu(); host.AddExtensionMenus(menu, n); Check(menu.Items.Count == 1, "extension menu registration"); host.Api.Start(); var task = System.Threading.Tasks.Task.Run(() => ApiService.Client(Path.Combine(dir, "ui"), "do ping")); var deadline = DateTime.UtcNow.AddSeconds(5); while (!task.IsCompleted && DateTime.UtcNow < deadline) { var frame = new System.Windows.Threading.DispatcherFrame(); System.Windows.Threading.Dispatcher.CurrentDispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Background, new Action(() => frame.Continue = false)); System.Windows.Threading.Dispatcher.PushFrame(frame); System.Threading.Thread.Sleep(5); }
                Check(task.IsCompleted && task.Result.Contains("pong"), "named pipe IPC round trip");
                InteractionTests(host);
                LinkTests(host);
                AttachCases(host);
                MenuCases();
                LazyContentGuardCase(host);
            }
            TabGroupCases(dir);
            SoloCases(dir);
            GhostCases(dir);
            BackupRetentionTests(dir);
            app.Shutdown();
        }
        private static T Field<T>(object instance, string name) { return (T)instance.GetType().GetField(name, System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic).GetValue(instance); }
        private static void SelectCategory(System.Windows.Controls.ListBox categories, int category)
        {
            categories.SelectedItem = categories.Items.Cast<System.Windows.Controls.ListBoxItem>().First(item => (int)item.Tag == category);
        }
        private static void RestoreSafetyTests(string dir)
        {
            var data = Path.Combine(dir, "restore-safety"); Directory.CreateDirectory(data);
            using (var host = new AppHost(Path.Combine(data, "deskpins.db"), testMode: true))
            {
                var restored = host.Library.Create(); restored.Title = "Backup title"; host.Library.Save(restored);
                var retained = host.Library.Create(); retained.Title = "Keep current"; host.Library.Save(retained);
                var source = Path.Combine(dir, "restore-source.db"); host.Library.Repository.Backup(source);
                restored.Title = "Current title"; host.Library.Save(restored); var id = restored.Id;
                var backup = host.RestoreBackupData(source, true, new[] { id });
                Check(File.Exists(backup) && host.Library.Notes[id].Title == "Backup title", "selective restore backs up current data before replacing matching note");
                Check(host.Library.Notes[retained.Id].Title == "Keep current", "selective restore retains unselected current notes");
                using (var before = new NoteRepository(backup)) Check(before.LoadMetadata().Single(n => n.Id == id).Title == "Current title", "restore protection backup contains the previous version");
                var secondBackup = host.RestoreBackupData(source, true, new[] { id });
                Check(secondBackup != backup && File.Exists(backup) && File.Exists(secondBackup), "consecutive restores never overwrite protection backups");
                var damaged = Path.Combine(dir, "damaged-restore.db"); File.WriteAllText(damaged, "not a database");
                var beforeCount = Directory.GetFiles(data, "before-restore-*.db").Length;
                Throws(() => host.RestoreBackupData(damaged, true, new[] { id }), "invalid restore source is rejected before backup and mutation");
                Check(Directory.GetFiles(data, "before-restore-*.db").Length == beforeCount && host.Library.Notes[id].Title == "Backup title", "invalid restore leaves current data and protection backups untouched");
                using (var invalid = new Sqlite(source)) invalid.Run("UPDATE notes SET metadata=? WHERE id=?;", Json.Text(new Note { Id = "mismatched-id" }), id);
                Throws(() => host.RestoreBackupData(source, true), "restore rejects inconsistent metadata identifiers");
                Check(host.Library.Notes[id].Title == "Backup title" && Directory.GetFiles(data, "before-restore-*.db").Length == beforeCount, "invalid identifiers never commit or create protection backups");
            }
        }
        private static void MarkdownTests()
        {
            Check(MarkdownRenderer.LooksLikeMarkdown("# 标题") && MarkdownRenderer.LooksLikeMarkdown("- 项目") && MarkdownRenderer.LooksLikeMarkdown("**粗体**") && !MarkdownRenderer.LooksLikeMarkdown("普通文本"), "markdown paste detection recognizes block and inline syntax");
            var font = new FontFamily("Verdana");
            var document = MarkdownRenderer.ToFlowDocument("# 标题\n\n**粗体** 与 *斜体* 与 `code` 与 [链接](https://example.com)\n\n- 一\n- 二\n\n> 引用\n\n```\nvar x = 1;\n```", 17, font);
            var blocks = document.Blocks.ToArray();
            var heading = blocks.OfType<Paragraph>().First();
            Check(heading.FontWeight == FontWeights.Bold && heading.FontSize > 17, "markdown heading gets bold paragraph sizing");
            var list = blocks.OfType<Paragraph>().Where(p => MarkdownList.TryMarker(p, out var ignored)).ToArray();
            Check(list.Length == 2 && list.All(p => new TextRange(p.ContentStart, p.ContentEnd).Text.TrimStart().StartsWith("•")), "markdown list renders marked list paragraphs");
            var quote = blocks.OfType<Paragraph>().FirstOrDefault(p => p.BorderThickness.Left > 0);
            Check(quote != null && quote.FontStyle == FontStyles.Italic, "markdown quote renders with a left rule");
            var code = blocks.OfType<Paragraph>().FirstOrDefault(p => p.FontFamily.Source.Contains("Consolas"));
            Check(code != null, "fenced code renders in monospace");
            var taskDocument = MarkdownRenderer.ToFlowDocument("- [ ] 待办\n- [x] 完成", 17, font);
            var taskParagraphs = taskDocument.Blocks.OfType<Paragraph>().Where(p => MarkdownList.TryMarker(p, out var ignored)).ToArray();
            Check(taskParagraphs.Length == 2 && taskParagraphs.Any(p => new TextRange(p.ContentStart, p.ContentEnd).Text.TrimStart().StartsWith("☑")), "task list renders checkboxes without an extra bullet");
            var taskCheckboxRuns = taskParagraphs.SelectMany(p => Descendants(p).OfType<Run>()).Where(r => MarkdownRenderer.IsCheckboxRun(r)).ToArray();
            Check(taskCheckboxRuns.Length == 2 && taskCheckboxRuns.All(r => r.FontFamily.Source == MarkdownRenderer.CheckboxFont.Source) && taskCheckboxRuns.Select(r => r.FontSize).Distinct().Count() == 1, "checked and unchecked task boxes share one glyph size");
            string taskMarkdown = MarkdownExporter.ToMarkdown(taskDocument, 17);
            Check(taskMarkdown.Contains("- [ ] 待办") && taskMarkdown.Contains("- [x] 完成"), "task list exports back to markdown checkboxes");
            var inlineParagraph = blocks.OfType<Paragraph>().First(p => new TextRange(p.ContentStart, p.ContentEnd).Text.Contains("粗体"));
            Check(Descendants(inlineParagraph).OfType<Run>().Any(r => r.FontWeight == FontWeights.Bold) && Descendants(inlineParagraph).OfType<Hyperlink>().Any(), "markdown inline emphasis and links render");

            var editor = new TextEditor();
            editor.Document.Blocks.Clear(); editor.Document.Blocks.Add(new Paragraph(new Run("**粗体** 与 *斜体* 与 [链接](https://example.com)")));
            editor.CaretPosition = editor.Document.ContentEnd;
            MarkdownEditing.CommitInline(editor);
            var committed = (Paragraph)editor.Document.Blocks.First();
            string committedText = new TextRange(committed.ContentStart, committed.ContentEnd).Text;
            Check(!committedText.Contains("**") && !committedText.Contains("*斜体*") && Descendants(committed).OfType<Run>().Any(r => r.FontWeight == FontWeights.Bold) && Descendants(committed).OfType<Run>().Any(r => r.FontStyle == FontStyles.Italic) && Descendants(committed).OfType<Hyperlink>().Any(), "typing markdown converts inline styles on enter");

            var lineEditor = new TextEditor();
            lineEditor.Document.Blocks.Clear(); lineEditor.Document.Blocks.Add(new Paragraph());
            lineEditor.CaretPosition = lineEditor.Document.ContentEnd; lineEditor.CaretPosition.InsertTextInRun("#"); lineEditor.CaretPosition = lineEditor.Document.ContentEnd;
            Check(MarkdownEditing.TryAutoFormat(lineEditor), "heading marker is consumed on space");
            var lineParagraph = (Paragraph)lineEditor.Document.Blocks.First();
            Check(new TextRange(lineParagraph.ContentStart, lineParagraph.ContentEnd).Text == "" && lineParagraph.FontWeight == FontWeights.Bold && lineParagraph.FontSize > lineEditor.Document.FontSize, "heading marker applies bold paragraph size");
            lineEditor.CaretPosition = lineEditor.Document.ContentEnd; lineEditor.CaretPosition.InsertTextInRun("标题"); lineEditor.CaretPosition = lineEditor.Document.ContentEnd;
            Check(MarkdownEditing.Enter(lineEditor), "enter after a heading inserts a normal paragraph");
            var afterHeading = lineEditor.Document.Blocks.OfType<Paragraph>().Last();
            Check(afterHeading.FontWeight == FontWeights.Normal && afterHeading.FontSize == lineEditor.Document.FontSize && lineEditor.CaretPosition.Paragraph == afterHeading, "heading enter continues in normal body text");

            var bulletEditor = new TextEditor();
            bulletEditor.Document.Blocks.Clear(); bulletEditor.Document.Blocks.Add(new Paragraph());
            bulletEditor.CaretPosition = bulletEditor.Document.ContentEnd; bulletEditor.CaretPosition.InsertTextInRun("- [ ]"); bulletEditor.CaretPosition = bulletEditor.Document.ContentEnd;
            Check(MarkdownEditing.TryAutoFormat(bulletEditor), "task marker is consumed on space");
            var bulletParagraph = (Paragraph)bulletEditor.Document.Blocks.First();
            Check(new TextRange(bulletParagraph.ContentStart, bulletParagraph.ContentEnd).Text.TrimStart().StartsWith("☐"), "task marker becomes a checkbox list item");
            Check(bulletParagraph.Padding.Left > 0 && bulletParagraph.TextIndent < 0, "auto-formatted task list uses compact body-aligned layout");

            var checkedEditor = new TextEditor();
            checkedEditor.Document.Blocks.Clear(); checkedEditor.Document.Blocks.Add(new Paragraph());
            checkedEditor.CaretPosition = checkedEditor.Document.ContentEnd; checkedEditor.CaretPosition.InsertTextInRun("- [x]"); checkedEditor.CaretPosition = checkedEditor.Document.ContentEnd;
            Check(MarkdownEditing.TryAutoFormat(checkedEditor) && new TextRange(checkedEditor.Document.ContentStart, checkedEditor.Document.ContentEnd).Text.Contains("☑"), "checked task marker becomes a checked checkbox");

            var bareTaskEditor = new TextEditor();
            bareTaskEditor.Document.Blocks.Clear(); bareTaskEditor.Document.Blocks.Add(new Paragraph());
            bareTaskEditor.CaretPosition = bareTaskEditor.Document.ContentEnd; bareTaskEditor.CaretPosition.InsertTextInRun("[ ]"); bareTaskEditor.CaretPosition = bareTaskEditor.Document.ContentEnd;
            Check(MarkdownEditing.TryAutoFormat(bareTaskEditor) && new TextRange(bareTaskEditor.Document.ContentStart, bareTaskEditor.Document.ContentEnd).Text.TrimStart().StartsWith("☐"), "bracketed task marker becomes a task list");
            var pipeQuoteEditor = new TextEditor();
            pipeQuoteEditor.Document.Blocks.Clear(); pipeQuoteEditor.Document.Blocks.Add(new Paragraph());
            pipeQuoteEditor.CaretPosition = pipeQuoteEditor.Document.ContentEnd; pipeQuoteEditor.CaretPosition.InsertTextInRun("|"); pipeQuoteEditor.CaretPosition = pipeQuoteEditor.Document.ContentEnd;
            Check(MarkdownEditing.TryAutoFormat(pipeQuoteEditor) && ((Paragraph)pipeQuoteEditor.Document.Blocks.First()).FontStyle == FontStyles.Italic, "pipe marker starts a quote");
            var inlineCodeType = new TextEditor();
            inlineCodeType.Document.Blocks.Clear(); inlineCodeType.Document.Blocks.Add(new Paragraph(new Run("`code`")));
            inlineCodeType.CaretPosition = inlineCodeType.Document.ContentEnd;
            Check(MarkdownEditing.TryAutoFormat(inlineCodeType), "inline code marker is consumed on space");
            var inlineCodeTypeParagraph = (Paragraph)inlineCodeType.Document.Blocks.First();
            Check(new TextRange(inlineCodeTypeParagraph.ContentStart, inlineCodeTypeParagraph.ContentEnd).Text == "code " && Descendants(inlineCodeTypeParagraph).OfType<Run>().Any(r => MarkdownRenderer.IsMonospace(r.FontFamily)), "inline code converts to monospace and keeps a trailing space");
            var inlineCodeSpace = inlineCodeTypeParagraph.Inlines.OfType<Run>().Last();
            Check(inlineCodeSpace.Text == " " && !MarkdownRenderer.IsMonospace(inlineCodeSpace.FontFamily), "content after inline code stays in body format");
            var fenceEditor = new TextEditor();
            fenceEditor.Document.Blocks.Clear();
            foreach (var line in new[] { "```", "line 1", "line 2", "```" }) fenceEditor.Document.Blocks.Add(new Paragraph(new Run(line)));
            fenceEditor.CaretPosition = ((Paragraph)fenceEditor.Document.Blocks.Last()).ContentEnd;
            Check(MarkdownEditing.TryAutoFormat(fenceEditor), "closed fenced block is recognized on space");
            var fenceParagraph = fenceEditor.Document.Blocks.OfType<Paragraph>().Single();
            Check(MarkdownRenderer.IsMonospace(fenceParagraph.FontFamily) && new TextRange(fenceParagraph.ContentStart, fenceParagraph.ContentEnd).Text.Contains("line 1") && new TextRange(fenceParagraph.ContentStart, fenceParagraph.ContentEnd).Text.Contains("line 2"), "fenced block becomes a single code paragraph");
            var quoteFromList = new TextEditor();
            quoteFromList.Document.Blocks.Clear(); quoteFromList.Document.Blocks.Add(new Paragraph(new Run("• 列表")));
            var quoteFromListParagraph = (Paragraph)quoteFromList.Document.Blocks.First();
            MarkdownList.Apply(quoteFromListParagraph, 0, "•", quoteFromList.Document.FontSize);
            quoteFromList.CaretPosition = quoteFromListParagraph.ContentEnd;
            MarkdownEditing.ToggleQuote(quoteFromList);
            Check(quoteFromListParagraph.TextIndent == 0 && quoteFromListParagraph.Padding.Left > 0, "quote resets list hanging indent to avoid clipped lines");
            var checkboxEditor = new TextEditor();
            checkboxEditor.Document.Blocks.Clear(); checkboxEditor.Document.Blocks.Add(new Paragraph(new Run("☐ 点击")));
            var checkboxWindow = new Window { Width = 220, Height = 100 };
            checkboxWindow.Content = checkboxEditor;
            Layout(checkboxWindow, 220, 100, "checkbox-toggle");
            var checkboxParagraph = (Paragraph)checkboxEditor.Document.Blocks.First();
            var checkboxRect = checkboxParagraph.ContentStart.GetCharacterRect(LogicalDirection.Forward);
            var checkboxRun = checkboxParagraph.Inlines.OfType<Run>().First();
            Check(MarkdownRenderer.IsCheckboxRun(checkboxRun) && checkboxRun.FontFamily.Source == MarkdownRenderer.CheckboxFont.Source, "task checkbox uses the unified symbol font");
            Check(checkboxEditor.ToggleCheckboxAt(new Point(checkboxRect.Left + checkboxRect.Width / 2, checkboxRect.Top + checkboxRect.Height / 2)) && new TextRange(checkboxParagraph.ContentStart, checkboxParagraph.ContentEnd).Text.StartsWith("☑"), "single click toggles a task checkbox");
            Check(checkboxEditor.ToggleCheckboxAt(new Point(checkboxRect.Right + 6, checkboxRect.Top + checkboxRect.Height / 2)) && new TextRange(checkboxParagraph.ContentStart, checkboxParagraph.ContentEnd).Text.StartsWith("☐"), "checkbox hit area extends past the glyph");

            var indentEditor = new TextEditor();
            indentEditor.Document.Blocks.Clear(); indentEditor.Document.Blocks.Add(new Paragraph(new Run("• 缩进")));
            var indentParagraph = (Paragraph)indentEditor.Document.Blocks.First();
            MarkdownList.Apply(indentParagraph, 0, "•", indentEditor.Document.FontSize);
            indentEditor.CaretPosition = indentParagraph.ContentEnd;
            double baseIndent = indentParagraph.Padding.Left;
            Check(MarkdownEditing.ChangeListIndent(indentEditor, false), "tab indents a list item");
            Check(indentParagraph.Padding.Left == baseIndent + MarkdownList.Step(indentEditor.Document.FontSize), "tab indents by two spaces");
            Check(Math.Abs(indentParagraph.Padding.Left + indentParagraph.TextIndent - MarkdownList.Step(indentEditor.Document.FontSize)) < 0.01, "tab moves the nested list marker visually");
            Check(MarkdownEditing.Enter(indentEditor), "enter after an indented list item creates the next item");
            var nextIndented = (Paragraph)indentEditor.CaretPosition.Paragraph;
            Check(nextIndented.Padding.Left == indentParagraph.Padding.Left && MarkdownList.TryMarker(nextIndented, out var indentedMarker) && indentedMarker == "•", "enter keeps the indented list style");
            Check(MarkdownEditing.ChangeListIndent(indentEditor, true) && nextIndented.Padding.Left == baseIndent, "shift tab outdents a list item");

            var indentedExit = new TextEditor();
            indentedExit.Document.Blocks.Clear(); indentedExit.Document.Blocks.Add(new Paragraph(new Run("• 缩进")));
            var indentedExitParagraph = (Paragraph)indentedExit.Document.Blocks.First();
            MarkdownList.Apply(indentedExitParagraph, 0, "•", indentedExit.Document.FontSize);
            indentedExit.CaretPosition = indentedExitParagraph.ContentEnd;
            MarkdownEditing.ChangeListIndent(indentedExit, false);
            Check(MarkdownEditing.Enter(indentedExit) && MarkdownEditing.Enter(indentedExit) && !MarkdownList.TryMarker(indentedExit.CaretPosition.Paragraph, out var exitMarker), "empty indented list item exits to body");
            var taskTabEditor = new TextEditor();
            taskTabEditor.Document.Blocks.Clear(); taskTabEditor.Document.Blocks.Add(new Paragraph());
            taskTabEditor.CaretPosition = taskTabEditor.Document.ContentEnd;
            Check(MarkdownEditing.Insert(taskTabEditor, "- [ ] 任务"), "task tab setup inserts a task");
            var taskTabParagraph = (Paragraph)taskTabEditor.Document.Blocks.OfType<Paragraph>().First(p => MarkdownList.TryMarker(p, out var taskTabMarker) && taskTabMarker == "☐");
            taskTabEditor.CaretPosition = taskTabParagraph.ContentEnd;
            double taskBaseIndent = taskTabParagraph.Padding.Left;
            Check(MarkdownEditing.ChangeListIndent(taskTabEditor, false) && taskTabParagraph.Padding.Left == taskBaseIndent + MarkdownList.Step(taskTabEditor.Document.FontSize), "tab indents a task item");
            Check(MarkdownEditing.Enter(taskTabEditor) && taskTabEditor.CaretPosition.Paragraph.Padding.Left == taskTabParagraph.Padding.Left, "task enter keeps the indented level");
            Check(MarkdownEditing.Enter(taskTabEditor) && !MarkdownList.TryMarker(taskTabEditor.CaretPosition.Paragraph, out var taskExitMarker), "empty indented task exits to body");
            var legacyTabEditor = new TextEditor();
            legacyTabEditor.Document.Blocks.Clear();
            var legacyTabList = new System.Windows.Documents.List { MarkerStyle = TextMarkerStyle.Disc };
            var legacyTabItem = new ListItem(); var legacyTabParagraph = new Paragraph(new Run("旧列表"));
            legacyTabItem.Blocks.Add(legacyTabParagraph); legacyTabList.ListItems.Add(legacyTabItem); legacyTabEditor.Document.Blocks.Add(legacyTabList);
            legacyTabEditor.CaretPosition = legacyTabParagraph.ContentEnd;
            Check(MarkdownEditing.ChangeListIndent(legacyTabEditor, false) && legacyTabParagraph.Padding.Left > 0 && MarkdownList.TryMarker(legacyTabParagraph, out var legacyTabMarker) && legacyTabMarker == "•" && !legacyTabEditor.Document.Blocks.OfType<System.Windows.Documents.List>().Any(), "tab converts and indents a legacy WPF list item");

            var spacedBullet = new TextEditor();
            spacedBullet.Document.Blocks.Clear(); spacedBullet.Document.Blocks.Add(new Paragraph(new Run("  • 一")));
            spacedBullet.CaretPosition = spacedBullet.Document.Blocks.First().ContentEnd;
            Check(MarkdownEditing.Enter(spacedBullet) && new TextRange(spacedBullet.CaretPosition.Paragraph.ContentStart, spacedBullet.CaretPosition.Paragraph.ContentEnd).Text == "  • ", "enter continues an indented raw bullet with the same spaces");
            var spacedNumber = new TextEditor();
            spacedNumber.Document.Blocks.Clear(); spacedNumber.Document.Blocks.Add(new Paragraph(new Run("  1. 一")));
            spacedNumber.CaretPosition = spacedNumber.Document.Blocks.First().ContentEnd;
            Check(MarkdownEditing.Enter(spacedNumber) && new TextRange(spacedNumber.CaretPosition.Paragraph.ContentStart, spacedNumber.CaretPosition.Paragraph.ContentEnd).Text == "  2. ", "enter continues an indented raw numbered list");
            var spacedTask = new TextEditor();
            spacedTask.Document.Blocks.Clear(); spacedTask.Document.Blocks.Add(new Paragraph(new Run("  ☐ 一")));
            spacedTask.CaretPosition = spacedTask.Document.Blocks.First().ContentEnd;
            Check(MarkdownEditing.Enter(spacedTask) && new TextRange(spacedTask.CaretPosition.Paragraph.ContentStart, spacedTask.CaretPosition.Paragraph.ContentEnd).Text.StartsWith("  ☐"), "enter continues an indented raw task item");
            Check(MarkdownEditing.Enter(spacedTask) && !MarkdownList.TryMarker(spacedTask.CaretPosition.Paragraph, out var spacedExit) && new TextRange(spacedTask.CaretPosition.Paragraph.ContentStart, spacedTask.CaretPosition.Paragraph.ContentEnd).Text.Trim().Length == 0, "empty indented raw list exits");
            var spacedAuto = new TextEditor();
            spacedAuto.Document.Blocks.Clear(); spacedAuto.Document.Blocks.Add(new Paragraph());
            spacedAuto.CaretPosition = spacedAuto.Document.ContentEnd; spacedAuto.CaretPosition.InsertTextInRun("    -"); spacedAuto.CaretPosition = spacedAuto.Document.ContentEnd;
            Check(MarkdownEditing.TryAutoFormat(spacedAuto), "four-space indented bullet marker is recognized on space");
            var spacedAutoParagraph = (Paragraph)spacedAuto.Document.Blocks.First();
            Check(MarkdownList.TryMarker(spacedAutoParagraph, out var spacedAutoMarker) && spacedAutoMarker == "•" && spacedAutoParagraph.Padding.Left == MarkdownList.Indent(1, "•", spacedAuto.Document.FontSize), "indented bullet keeps its indentation level");
            var rawTabEditor = new TextEditor();
            rawTabEditor.Document.Blocks.Clear(); rawTabEditor.Document.Blocks.Add(new Paragraph(new Run("  • 一")));
            rawTabEditor.CaretPosition = rawTabEditor.Document.Blocks.First().ContentEnd;
            Check(MarkdownEditing.ChangeListIndent(rawTabEditor, false) && new TextRange(rawTabEditor.Document.ContentStart, rawTabEditor.Document.ContentEnd).Text.StartsWith("      • 一"), "tab adds four spaces to a manually spaced bullet");
            Check(MarkdownEditing.Enter(rawTabEditor) && new TextRange(rawTabEditor.CaretPosition.Paragraph.ContentStart, rawTabEditor.CaretPosition.Paragraph.ContentEnd).Text.StartsWith("      • "), "enter preserves manually spaced indentation");
            Check(MarkdownEditing.ChangeListIndent(rawTabEditor, true) && new TextRange(rawTabEditor.CaretPosition.Paragraph.ContentStart, rawTabEditor.CaretPosition.Paragraph.ContentEnd).Text.StartsWith("  • "), "shift tab removes four spaces from a manually spaced bullet");
            var plainTabEditor = new TextEditor();
            plainTabEditor.Document.Blocks.Clear(); plainTabEditor.Document.Blocks.Add(new Paragraph(new Run("正文")));
            plainTabEditor.CaretPosition = plainTabEditor.Document.Blocks.First().ContentEnd;
            Check(MarkdownEditing.ChangeListIndent(plainTabEditor, false) && new TextRange(plainTabEditor.Document.ContentStart, plainTabEditor.Document.ContentEnd).Text.TrimEnd('\r', '\n') == "正文    ", "tab inserts four spaces in body text");
            Check(MarkdownEditing.ChangeListIndent(plainTabEditor, true) && new TextRange(plainTabEditor.Document.ContentStart, plainTabEditor.Document.ContentEnd).Text.TrimEnd('\r', '\n') == "正文", "shift tab removes four spaces from body text");
            var wideTask = new TextEditor();
            wideTask.Document.Blocks.Clear(); wideTask.Document.Blocks.Add(new Paragraph());
            wideTask.CaretPosition = wideTask.Document.ContentEnd; wideTask.CaretPosition.InsertTextInRun("［　］"); wideTask.CaretPosition = wideTask.Document.ContentEnd;
            Check(MarkdownEditing.TryAutoFormat(wideTask) && new TextRange(wideTask.Document.ContentStart, wideTask.Document.ContentEnd).Text.TrimStart().StartsWith("☐"), "full-width bracketed task marker is recognized");

            var quoteEditor = new TextEditor();
            quoteEditor.Document.Blocks.Clear(); quoteEditor.Document.Blocks.Add(new Paragraph());
            quoteEditor.CaretPosition = quoteEditor.Document.ContentEnd; quoteEditor.CaretPosition.InsertTextInRun(">"); quoteEditor.CaretPosition = quoteEditor.Document.ContentEnd;
            Check(MarkdownEditing.TryAutoFormat(quoteEditor), "quote marker is consumed on space");
            var quoteParagraph = (Paragraph)quoteEditor.Document.Blocks.First();
            Check(quoteParagraph.FontStyle == FontStyles.Italic && quoteParagraph.BorderThickness.Left > 0, "quote marker applies quote styling");

            var orderedEditor = new TextEditor();
            orderedEditor.Document.Blocks.Clear(); orderedEditor.Document.Blocks.Add(new Paragraph());
            orderedEditor.CaretPosition = orderedEditor.Document.ContentEnd; orderedEditor.CaretPosition.InsertTextInRun("1."); orderedEditor.CaretPosition = orderedEditor.Document.ContentEnd;
            Check(MarkdownEditing.TryAutoFormat(orderedEditor) && new TextRange(orderedEditor.Document.ContentStart, orderedEditor.Document.ContentEnd).Text.TrimStart().StartsWith("1."), "numbered marker becomes a compact numbered list");

            var explicitOrderedEditor = new TextEditor();
            explicitOrderedEditor.Document.Blocks.Clear(); explicitOrderedEditor.Document.Blocks.Add(new Paragraph(new Run("3. xxx"))); explicitOrderedEditor.Document.Blocks.Add(new Paragraph());
            explicitOrderedEditor.CaretPosition = explicitOrderedEditor.Document.Blocks.Last().ContentEnd;
            explicitOrderedEditor.CaretPosition.InsertTextInRun("4."); explicitOrderedEditor.CaretPosition = explicitOrderedEditor.Document.Blocks.Last().ContentEnd;
            Check(MarkdownEditing.TryAutoFormat(explicitOrderedEditor) && MarkdownList.TryMarker(explicitOrderedEditor.CaretPosition.Paragraph, out var explicitOrderedMarker) && explicitOrderedMarker == "4.", "typed ordered number is preserved on space");

            var orderedNestEditor = new TextEditor();
            orderedNestEditor.Document.Blocks.Clear(); orderedNestEditor.Document.Blocks.Add(new Paragraph(new Run("3. xxx")));
            var orderedParent = (Paragraph)orderedNestEditor.Document.Blocks.First();
            MarkdownList.Apply(orderedParent, 0, "3.", orderedNestEditor.Document.FontSize);
            orderedNestEditor.CaretPosition = orderedParent.ContentEnd;
            Check(MarkdownEditing.Enter(orderedNestEditor) && MarkdownList.TryMarker(orderedNestEditor.CaretPosition.Paragraph, out var continuedOrderedMarker) && continuedOrderedMarker == "4.", "enter continues the typed ordered sequence");
            var orderedChild = orderedNestEditor.CaretPosition.Paragraph;
            Check(MarkdownEditing.ChangeListIndent(orderedNestEditor, false), "tab indents a continued ordered item");
            Check(MarkdownList.TryMarker(orderedChild, out var nestedOrderedMarker) && nestedOrderedMarker == "1." && MarkdownList.LevelFromPrefix(orderedChild) == 1, "tab starts a nested ordered sequence at one");
            Check(Math.Abs(orderedChild.Padding.Left + orderedChild.TextIndent - MarkdownList.Step(orderedNestEditor.Document.FontSize)) < 0.01, "continued ordered item visibly indents on tab");
            orderedNestEditor.CaretPosition.InsertTextInRun("child"); orderedNestEditor.CaretPosition = orderedChild.ContentEnd;
            Check(MarkdownEditing.Enter(orderedNestEditor) && MarkdownList.TryMarker(orderedNestEditor.CaretPosition.Paragraph, out var nestedNextMarker) && nestedNextMarker == "2.", "enter continues the nested ordered sequence");
            var orderedNext = orderedNestEditor.CaretPosition.Paragraph;
            Check(MarkdownEditing.ChangeListIndent(orderedNestEditor, true) && MarkdownList.TryMarker(orderedNext, out var outdentedOrderedMarker) && outdentedOrderedMarker == "4." && MarkdownList.LevelFromPrefix(orderedNext) == 0, "shift tab rejoins the parent ordered sequence");
            MarkdownList.ReplaceMarker(orderedNext, "☐");
            Check(MarkdownList.TryMarker(orderedNext, out var replacedNestedMarker) && replacedNestedMarker == "☐", "list marker replacement works with a separate level prefix run");
            orderedNestEditor.CaretPosition = orderedNext.ContentEnd;
            MarkdownEditing.ChangeListIndent(orderedNestEditor, false);
            MarkdownEditing.ApplyBulletList(orderedNestEditor, false);
            Check(MarkdownList.TryMarker(orderedNext, out var resetListMarker) && resetListMarker == "•" && MarkdownList.LevelFromPrefix(orderedNext) == 0 && orderedNext.Padding.Left == MarkdownList.Indent(0, "•", orderedNestEditor.Document.FontSize), "list menu clears stale nesting metadata");

            var undoEditor = new TextEditor();
            undoEditor.Document.Blocks.Clear(); undoEditor.Document.Blocks.Add(new Paragraph());
            undoEditor.CaretPosition = undoEditor.Document.ContentEnd; undoEditor.CaretPosition.InsertTextInRun("#"); undoEditor.CaretPosition = undoEditor.Document.ContentEnd;
            Check(MarkdownEditing.TryAutoFormat(undoEditor) && new TextRange(undoEditor.Document.ContentStart, undoEditor.Document.ContentEnd).Text.Trim().Length == 0, "heading marker conversion groups into the editor change block");

            var pasteEditor = new TextEditor();
            pasteEditor.Document.Blocks.Clear(); pasteEditor.Document.Blocks.Add(new Paragraph());
            pasteEditor.CaretPosition = pasteEditor.Document.ContentEnd;
            Check(MarkdownEditing.Insert(pasteEditor, "# 粘贴标题\n\n- 甲\n- 乙"), "markdown block paste is inserted");
            Check(pasteEditor.Document.Blocks.OfType<Paragraph>().Any(p => p.FontWeight == FontWeights.Bold) && pasteEditor.Document.Blocks.OfType<Paragraph>().Any(p => MarkdownList.TryMarker(p, out var ignored)), "pasted markdown renders blocks");
            var inlinePasteEditor = new TextEditor();
            inlinePasteEditor.Document.Blocks.Clear(); inlinePasteEditor.Document.Blocks.Add(new Paragraph());
            inlinePasteEditor.CaretPosition = inlinePasteEditor.Document.ContentEnd;
            Check(MarkdownEditing.Insert(inlinePasteEditor, "**行内粘贴**"), "inline markdown paste is inserted");
            Check(Descendants(inlinePasteEditor.Document.Blocks.First()).OfType<Run>().Any(r => r.FontWeight == FontWeights.Bold), "inline markdown paste applies formatting");

            var menuEditor = new TextEditor();
            menuEditor.Document.Blocks.Clear(); menuEditor.Document.Blocks.Add(new Paragraph(new Run("菜单标题")));
            menuEditor.CaretPosition = menuEditor.Document.ContentEnd;
            MarkdownEditing.ApplyHeading(menuEditor, 2);
            var menuHeading = (Paragraph)menuEditor.Document.Blocks.First();
            Check(menuHeading.FontWeight == FontWeights.Bold && menuHeading.FontSize > menuEditor.Document.FontSize, "markdown menu applies heading level");
            MarkdownEditing.ApplyHeading(menuEditor, 0);
            Check(menuHeading.FontWeight == FontWeights.Normal && menuHeading.FontSize == menuEditor.Document.FontSize, "markdown menu body resets heading");
            MarkdownEditing.ToggleQuote(menuEditor);
            Check(menuHeading.BorderThickness.Left > 0 && menuHeading.FontStyle == FontStyles.Italic, "markdown menu toggles quote on");
            MarkdownEditing.ToggleQuote(menuEditor);
            Check(menuHeading.BorderThickness.Left == 0 && menuHeading.FontStyle == FontStyles.Normal, "markdown menu toggles quote off");
            MarkdownEditing.ApplyCodeBlock(menuEditor);
            Check(menuHeading.FontFamily.Source.Contains("Consolas"), "markdown menu applies code block");
            var ruleEditor = new TextEditor();
            ruleEditor.Document.Blocks.Clear(); ruleEditor.Document.Blocks.Add(new Paragraph(new Run("上方")));
            ruleEditor.CaretPosition = ruleEditor.Document.ContentEnd;
            MarkdownEditing.InsertHorizontalRule(ruleEditor);
            Check(ruleEditor.Document.Blocks.OfType<Paragraph>().Any(p => new TextRange(p.ContentStart, p.ContentEnd).Text.Trim() == "────"), "markdown menu inserts a horizontal rule");
            Check(MarkdownExporter.ToMarkdown(ruleEditor.Document, ruleEditor.Document.FontSize).Contains("---"), "horizontal rule exports as markdown");
            var taskMenuEditor = new TextEditor();
            taskMenuEditor.Document.Blocks.Clear(); taskMenuEditor.Document.Blocks.Add(new Paragraph(new Run("菜单任务")));
            taskMenuEditor.CaretPosition = taskMenuEditor.Document.ContentEnd;
            MarkdownEditing.ApplyTaskList(taskMenuEditor);
            Check(new TextRange(taskMenuEditor.Document.ContentStart, taskMenuEditor.Document.ContentEnd).Text.TrimStart().StartsWith("☐") && ((Paragraph)taskMenuEditor.Document.Blocks.First()).Padding.Left > 0, "markdown menu applies task list");
            var inlineCodeEditor = new TextEditor();
            inlineCodeEditor.Document.Blocks.Clear(); inlineCodeEditor.Document.Blocks.Add(new Paragraph(new Run("行内代码")));
            var inlineCodeParagraph = (Paragraph)inlineCodeEditor.Document.Blocks.First();
            inlineCodeEditor.Selection.Select(inlineCodeParagraph.ContentStart, inlineCodeParagraph.ContentEnd);
            Check(MarkdownEditing.ApplyInlineCode(inlineCodeEditor), "markdown menu applies inline code");
            Check((inlineCodeEditor.Selection.GetPropertyValue(TextElement.FontFamilyProperty) as FontFamily)?.Source.Contains("Consolas") == true, "inline code uses a monospace font");
            var convertEditor = new TextEditor();
            convertEditor.Document.Blocks.Clear(); convertEditor.Document.Blocks.Add(new Paragraph(new Run("**转换**")));
            convertEditor.Selection.Select(convertEditor.Document.ContentStart, convertEditor.Document.ContentEnd);
            Check(MarkdownEditing.ConvertSelection(convertEditor) && !new TextRange(convertEditor.Document.ContentStart, convertEditor.Document.ContentEnd).Text.Contains("**") && Descendants(convertEditor.Document.Blocks.First()).OfType<Run>().Any(r => r.FontWeight == FontWeights.Bold), "markdown menu converts selected source text");

            var layoutDocument = MarkdownRenderer.ToFlowDocument("body\n\n- one\n\n1. two\n\n- [ ] task", 12, font);
            var layoutParagraphs = layoutDocument.Blocks.OfType<Paragraph>().ToArray();
            var bullet = layoutParagraphs.First(p => MarkdownList.TryMarker(p, out var bulletMarker) && bulletMarker == "•");
            var numbered = layoutParagraphs.First(p => MarkdownList.TryMarker(p, out var numberMarker) && numberMarker == "1.");
            var task = layoutParagraphs.First(p => MarkdownList.TryMarker(p, out var taskMarker) && taskMarker == "☐");
            Check(!layoutDocument.Blocks.OfType<System.Windows.Documents.List>().Any(), "markdown lists no longer use WPF list blocks");
            Check(bullet.Margin.Top == 1 && numbered.Margin.Top == 1 && task.Margin.Top == 1, "markdown lists use uniform tight spacing");
            Check(bullet.Padding.Left > 0 && bullet.TextIndent < 0 && numbered.Padding.Left > 0 && numbered.TextIndent < 0 && task.Padding.Left > 0 && task.TextIndent < 0, "markdown lists use a hanging indent at the body edge");
            Check(bullet.Padding.Left == MarkdownList.Indent(0, "•", 12) && numbered.Padding.Left == MarkdownList.Indent(0, "1.", 12) && task.Padding.Left == MarkdownList.Indent(0, "☐", 12), "markdown list indents follow marker width consistently");

            var previewWindow = new Window { Width = 320, Height = 360 };
            var previewEditor = new TextEditor { Document = MarkdownRenderer.ToFlowDocument("abc\n\n阿斯蒂芬\n\n- xx\n\n1. xx\n2. xx\n\n- xx\n  - xx\n  - xx\n\n- [ ] xxx\n- [x] xxx", 14, new FontFamily("Verdana")), Background = Ui.Brush("#F2F0C4") };
            previewWindow.Content = previewEditor;
            Layout(previewWindow, 320, 360, "markdown-lists");

            var taskEnter = new TextEditor();
            taskEnter.Document.Blocks.Clear(); taskEnter.Document.Blocks.Add(new Paragraph());
            taskEnter.CaretPosition = taskEnter.Document.ContentEnd;
            Check(MarkdownEditing.Insert(taskEnter, "- [ ] 任务"), "task enter setup inserts a task list");
            var taskParagraph = taskEnter.Document.Blocks.OfType<Paragraph>().First(p => MarkdownList.TryMarker(p, out var taskMarker) && taskMarker == "☐");
            taskEnter.CaretPosition = taskParagraph.ContentEnd;
            Check(MarkdownEditing.Enter(taskEnter), "enter in a task item starts a new task item");
            var nextTask = (Paragraph)taskEnter.CaretPosition.Paragraph;
            Check(new TextRange(nextTask.ContentStart, nextTask.ContentEnd).Text.TrimStart().StartsWith("☐") && taskEnter.Document.Blocks.OfType<Paragraph>().Count(p => MarkdownList.TryMarker(p, out var marker) && marker == "☐") == 2, "new task item starts with an unchecked checkbox");
            Check(MarkdownEditing.Enter(taskEnter) && nextTask.Padding.Left == 0 && new TextRange(nextTask.ContentStart, nextTask.ContentEnd).Text.Trim().Length == 0, "enter on an empty task item exits the task list");

            var quoteEnter = new TextEditor();
            quoteEnter.Document.Blocks.Clear(); quoteEnter.Document.Blocks.Add(new Paragraph());
            quoteEnter.CaretPosition = quoteEnter.Document.ContentEnd;
            MarkdownEditing.ToggleQuote(quoteEnter);
            var emptyQuoteParagraph = (Paragraph)quoteEnter.Document.Blocks.First();
            Check(MarkdownEditing.Enter(quoteEnter) && emptyQuoteParagraph.Parent == null && quoteEnter.CaretPosition.Paragraph.Parent is FlowDocument, "enter on an empty quote exits to body text");
            var filledQuote = new TextEditor();
            filledQuote.Document.Blocks.Clear(); filledQuote.Document.Blocks.Add(new Paragraph(new Run("引用行")));
            filledQuote.CaretPosition = filledQuote.Document.ContentEnd;
            MarkdownEditing.ToggleQuote(filledQuote);
            var filledQuoteParagraph = (Paragraph)filledQuote.Document.Blocks.First();
            Check(MarkdownEditing.Enter(filledQuote) && filledQuoteParagraph.Parent is FlowDocument && filledQuoteParagraph.BorderThickness.Left > 0 && filledQuote.CaretPosition.Paragraph.Parent is FlowDocument, "enter inside a quote exits to a new body paragraph");

            var codeEnter = new TextEditor();
            codeEnter.Document.Blocks.Clear(); codeEnter.Document.Blocks.Add(new Paragraph(new Run("var x = 1;")));
            codeEnter.CaretPosition = codeEnter.Document.ContentEnd;
            MarkdownEditing.ApplyCodeBlock(codeEnter);
            Check(MarkdownEditing.Enter(codeEnter) && !codeEnter.CaretPosition.Paragraph.FontFamily.Source.Contains("Consolas"), "enter inside a code block exits to body text");

            string markdown = MarkdownExporter.ToMarkdown(document);
            Check(markdown.Contains("# 标题") && markdown.Contains("- 一") && markdown.Contains("**粗体**") && markdown.Contains("[链接](https://example.com)") && markdown.Contains("```"), "flow document exports headings, lists, emphasis, links and code");

            var note = new Note { FontName = "Verdana", FontSize = 10 };
            var saved = new TextEditor(); saved.Document = MarkdownRenderer.ToFlowDocument("# 标题\n\n- 一\n- 二\n\n**粗体**", 17, font); saved.Write(note);
            var reloaded = new TextEditor(); reloaded.Read(note);
            Check(reloaded.PlainText.Contains("标题") && reloaded.PlainText.Contains("一") && !reloaded.PlainText.Contains("#") && reloaded.Document.Blocks.OfType<Paragraph>().Any(p => MarkdownList.TryMarker(p, out var marker) && marker == "•"), "markdown rendering survives RTF round trip");
            var reloadedList = (Paragraph)reloaded.Document.Blocks.OfType<Paragraph>().First(p => MarkdownList.TryMarker(p, out var listMarker));
            Check(reloadedList.Padding.Left > 0 && reloadedList.TextIndent < 0, "markdown list hanging indent survives RTF round trip: pad=" + reloadedList.Padding.Left + " indent=" + reloadedList.TextIndent);
            var reloadedHeading = (Paragraph)reloaded.Document.Blocks.First();
            var reloadedRange = new TextRange(reloadedHeading.ContentStart, reloadedHeading.ContentEnd);
            Check((double)reloadedRange.GetPropertyValue(TextElement.FontSizeProperty) > 17 && (FontWeight)reloadedRange.GetPropertyValue(TextElement.FontWeightProperty) == FontWeights.Bold, "markdown heading styling survives RTF round trip");
            string reloadedMarkdown = MarkdownExporter.ToMarkdown(reloaded.Document, 17);
            Check(reloadedMarkdown.Contains("# 标题") && reloadedMarkdown.Contains("**粗体**"), "markdown export still recognizes headings after RTF reload");

            var nestedNote = new Note { FontName = "Verdana", FontSize = 10 };
            var nestedEditor = new TextEditor(); nestedEditor.Document = MarkdownRenderer.ToFlowDocument("- 一\n  - 嵌套", 14, font); nestedEditor.Write(nestedNote);
            Check(!nestedNote.PlainText.Contains("​"), "markdown list level markers stay out of plain text");
            var nestedReload = new TextEditor(); nestedReload.Read(nestedNote);
            var nestedParagraph = nestedReload.Document.Blocks.OfType<Paragraph>().Last(p => MarkdownList.TryMarker(p, out var nestedMarker) && nestedMarker == "•");
            Check(nestedParagraph.Padding.Left > MarkdownList.Indent(0, "•", nestedReload.Document.FontSize), "nested markdown list level survives RTF round trip");
            Check(Math.Abs(nestedParagraph.Padding.Left + nestedParagraph.TextIndent - MarkdownList.Step(nestedReload.Document.FontSize)) < 0.01, "nested list visual indent survives RTF round trip");

            var nestedOrderedDocument = MarkdownRenderer.ToFlowDocument("3. 父\n   1. 子", 14, font);
            Check(MarkdownList.LevelFromPrefix(nestedOrderedDocument.Blocks.OfType<Paragraph>().Last()) == 1, "ordered markdown nesting renders at the child level");
            string nestedOrderedMarkdown = MarkdownExporter.ToMarkdown(nestedOrderedDocument, 14);
            var nestedOrderedRoundTrip = MarkdownRenderer.ToFlowDocument(nestedOrderedMarkdown, 14, font);
            Check(MarkdownList.LevelFromPrefix(nestedOrderedRoundTrip.Blocks.OfType<Paragraph>().Last()) == 1, "ordered list nesting survives markdown export");

            Console.WriteLine("LEGACY-1");
            var legacyEditor = new TextEditor();
            legacyEditor.Document.Blocks.Clear(); legacyEditor.Document.Blocks.Add(new Paragraph(new Run("body")));
            var legacyList = new System.Windows.Documents.List { MarkerStyle = TextMarkerStyle.Disc };
            var legacyItem = new ListItem();
            legacyItem.Blocks.Add(new Paragraph(new Run("旧列表")));
            legacyList.ListItems.Add(legacyItem); legacyEditor.Document.Blocks.Add(legacyList);
            var legacyNote = new Note { FontName = "Verdana", FontSize = 10 }; legacyEditor.Write(legacyNote);
            Console.WriteLine("LEGACY-2");
            var convertedEditor = new TextEditor(); convertedEditor.Read(legacyNote);
            Console.WriteLine("LEGACY-3");
            Check(!convertedEditor.Document.Blocks.OfType<System.Windows.Documents.List>().Any() && convertedEditor.Document.Blocks.OfType<Paragraph>().Any(p => MarkdownList.TryMarker(p, out var legacyMarker) && legacyMarker == "•" && p.Padding.Left > 0), "legacy WPF lists convert to markdown list paragraphs on load");

            var nestedLegacyEditor = new TextEditor();
            nestedLegacyEditor.Document.Blocks.Clear();
            var nestedOuter = new System.Windows.Documents.List { MarkerStyle = TextMarkerStyle.Disc };
            var outerItem = new ListItem(); outerItem.Blocks.Add(new Paragraph(new Run("外层")));
            var innerList = new System.Windows.Documents.List { MarkerStyle = TextMarkerStyle.Disc };
            var innerItem = new ListItem(); innerItem.Blocks.Add(new Paragraph(new Run("内层"))); innerList.ListItems.Add(innerItem);
            outerItem.Blocks.Add(innerList); nestedOuter.ListItems.Add(outerItem); nestedLegacyEditor.Document.Blocks.Add(nestedOuter);
            var nestedLegacyNote = new Note { FontName = "Verdana", FontSize = 10 }; nestedLegacyEditor.Write(nestedLegacyNote);
            var nestedConverted = new TextEditor(); nestedConverted.Read(nestedLegacyNote);
            var convertedLists = nestedConverted.Document.Blocks.OfType<Paragraph>().Where(p => MarkdownList.TryMarker(p, out var unused)).ToArray();
            Check(convertedLists.Length == 2 && convertedLists[1].Padding.Left > convertedLists[0].Padding.Left && !nestedConverted.Document.Blocks.OfType<System.Windows.Documents.List>().Any(), "legacy nested lists keep their depth after conversion");
        }

        private static void InteractionTests(AppHost host)
        {
            var first = host.Library.Create(); var second = host.Library.Create();
            foreach (var language in new[] { DeskPins.App.Localization.Chinese, DeskPins.App.Localization.English })
            {
                Ui.LoadLanguage(language);
                using (var trayMenu = host.BuildTrayMenu())
                {
                    var trayItems = trayMenu.Items.OfType<System.Windows.Forms.ToolStripMenuItem>().ToArray();
                    var createItems = trayItems.Single(i => i.Text == Ui.Text("新建")).DropDownItems.OfType<System.Windows.Forms.ToolStripMenuItem>().ToArray();
                    Check(trayItems.Length == 8 && createItems.Length == 3 && createItems.Any(i => i.Text == Ui.Text("从屏幕截取新建…")), "tray menu groups creation actions " + language);
                    Check(trayMenu.ShowItemToolTips && createItems.Single(i => i.Text == Ui.Text("从屏幕截取新建…")).ToolTipText == Ui.Text("框选屏幕区域并创建图片便签（Esc 取消）"), "tray menu explains screen capture " + language);
                    Check(createItems.Single(i => i.Text == Ui.Text("从屏幕截取新建…")).ShortcutKeyDisplayString == "", "screen capture does not advertise an unsupported shortcut " + language);
                    Check(trayItems.Single(i => i.Text == Ui.Text("新建便签")).ShortcutKeyDisplayString == host.Library.Catalog.Settings.GlobalNewKey, "tray new note displays configured global shortcut " + language);
                }
            }
            Ui.LoadLanguage(DeskPins.App.Localization.Chinese);
            host.Focus(first); Check(System.Windows.Input.FocusManager.GetFocusedElement(host.Windows[first.Id]) == host.Windows[first.Id].TextEditor, "focusing note targets text editor for immediate typing");
            host.NoteActivated(host.Windows[first.Id]); host.NoteActivated(host.Windows[second.Id]);
            var focusOrder = Field<System.Collections.Generic.List<string>>(host, "focusOrder");
            Check(focusOrder.Last() == second.Id, "activation moves the newest note to the front of focus order");
            host.NoteActivated(host.Windows[first.Id]);
            Check(focusOrder.Last() == first.Id && focusOrder.Count(id => id == first.Id) == 1, "refocusing a note moves it to the front without duplicates");
            var copyTarget = Path.Combine(Path.GetDirectoryName(Path.GetDirectoryName(host.Library.Repository.FilePath)), "data-copy-target");
            var copyPointer = Path.Combine(copyTarget, "pointer.txt");
            host.ApplyDataDirectory(copyTarget, copyPointer);
            Check(File.Exists(Path.Combine(copyTarget, "deskpins.db")) && File.ReadAllText(copyPointer).Trim() == Path.GetFullPath(copyTarget), "data directory migration copies database and pointer");
            var copyBytes = File.ReadAllBytes(Path.Combine(copyTarget, "deskpins.db")); host.ValidateDataDirectory(copyTarget);
            Check(copyBytes.SequenceEqual(File.ReadAllBytes(Path.Combine(copyTarget, "deskpins.db"))), "data directory preflight never modifies an existing database");
            Throws(() => host.ValidateDataDirectory(Path.Combine(host.DataDirectory, "child")), "data directory preflight rejects current directory descendants");
            var foreignTarget = Path.Combine(Path.GetDirectoryName(copyTarget), "foreign-data-target"); Directory.CreateDirectory(foreignTarget);
            var foreignDatabase = Path.Combine(foreignTarget, "deskpins.db"); using (var foreignDb = new Sqlite(foreignDatabase)) foreignDb.Execute("CREATE TABLE sample(value TEXT);");
            var foreignBytes = File.ReadAllBytes(foreignDatabase); Throws(() => host.ValidateDataDirectory(foreignTarget), "data directory preflight rejects foreign database");
            Check(foreignBytes.SequenceEqual(File.ReadAllBytes(foreignDatabase)), "rejected target database remains unchanged");
            Check(host.ApplySettingsReport().Count == 0, "test mode does not register hotkeys or start network listeners");
            int attempts = 0;
            var stepErrors = AppHost.ApplySteps(new[] {
                new System.Collections.Generic.KeyValuePair<string, Action>("first", () => { attempts++; throw new IOException("test failure"); }),
                new System.Collections.Generic.KeyValuePair<string, Action>("second", () => attempts++),
                new System.Collections.Generic.KeyValuePair<string, Action>("third", () => attempts++) });
            Check(attempts == 3 && stepErrors.Count == 1 && stepErrors[0].Contains("first"), "application steps report individual failure without skipping later actions");
            host.ApplyDataDirectory(host.DataDirectory, copyPointer);
            Check(File.ReadAllText(copyPointer).Trim() == host.DataDirectory, "data directory can reset a pending pointer to the running directory");
            var explicitOwner = new Window(); new WindowInteropHelper(explicitOwner).EnsureHandle(); var ownerDialog = new Window { Owner = explicitOwner, ShowInTaskbar = false }; Ui.FitDialog(ownerDialog);
            Check(ReferenceEquals(ownerDialog.Owner, explicitOwner), "dialog fitting preserves explicitly supplied owner"); ownerDialog.Close(); explicitOwner.Close();
            var firstWindow = host.Windows[first.Id];
            Ui.LoadLanguage("en-US");
            Check(Ui.Text("管理便签…") == "Manage notes…", "tray and note manage label translates");
            typeof(AppHost).GetMethod("RefreshLanguageSurfaces", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic).Invoke(host, null);
            Check(Field<System.Windows.Controls.Button>(firstWindow, "closeButton").ToolTip.ToString() == "Close note (recoverable)", "language refresh updates live note chrome");
            Ui.LoadLanguage("zh-CN");
            typeof(AppHost).GetMethod("RefreshLanguageSurfaces", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic).Invoke(host, null);
            Check(Field<System.Windows.Controls.Button>(firstWindow, "closeButton").ToolTip.ToString() == "关闭便签（可恢复）", "language refresh restores live note chrome");
            var manager = new ManagerWindow(host);
            var managerMenu = (System.Windows.Controls.ContextMenu)typeof(ManagerWindow).GetMethod("Context", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance).Invoke(manager, null);
            Check(managerMenu.Items.OfType<System.Windows.Controls.MenuItem>().Any(i => i.Header.ToString() == Ui.Text("设置标题…")), "manager note menu exposes Set title");
            var categories = Field<System.Windows.Controls.ListBox>(manager, "categories"); var listing = Field<System.Windows.Controls.ListBox>(manager, "notes");
            Check(categories.Items.Count == 11, "manager keeps the icon category rail");
            var railItems = categories.Items.Cast<System.Windows.Controls.ListBoxItem>().ToArray();
            Check(railItems.All(i => i.Content is System.Windows.Controls.StackPanel && ((System.Windows.Controls.StackPanel)i.Content).Children.OfType<System.Windows.Controls.TextBlock>().Count() == 2), "manager rail shows an icon with a caption");
            var railIcon = ((System.Windows.Controls.StackPanel)railItems[0].Content).Children.OfType<System.Windows.Controls.TextBlock>().First(); var railCaption = ((System.Windows.Controls.StackPanel)railItems[0].Content).Children.OfType<System.Windows.Controls.TextBlock>().Last();
            Check(railIcon.FontFamily.Source == "Segoe MDL2 Assets" && railCaption.FontSize == 11 && railCaption.MaxWidth == 78 && railCaption.TextAlignment == TextAlignment.Center && railCaption.HorizontalAlignment == HorizontalAlignment.Center, "manager rail centers a readable icon caption");
            Check(((System.Windows.Controls.StackPanel)railItems.Single(i => (int)i.Tag == 10).Content).Children.OfType<System.Windows.Controls.TextBlock>().Last().Text == Ui.Text("搜索结果"), "manager rail localizes the search category");
            Check(railItems.Select(i => (int)i.Tag).SequenceEqual(new[] { 0, 1, 2, 9, 8, 3, 4, 5, 6, 7, 10 }), "manager rail places tags below stacks and stored below tags");
            SelectCategory(categories, 1); listing.SelectedItems.Add(first); listing.SelectedItems.Add(second); manager.Refresh();
            Check(listing.SelectedItems.Count == 2, "manager refresh preserves multiple selection");
            var folder = new Folder { Name = "Collection added while manager is open" }; host.Library.Catalog.Folders.Add(folder); SelectCategory(categories, 8);
            var tree = Field<System.Windows.Controls.TreeView>(manager, "tree"); folder.Name = "Renamed collection"; host.Library.SaveCatalog(); manager.Refresh();
            var renamedNode = TreeItems(tree.Items).FirstOrDefault(n => n.Tag is Folder f && f.Id == folder.Id);
            Check(renamedNode != null && ((System.Windows.Controls.Grid)renamedNode.Header).Children.OfType<System.Windows.Controls.TextBlock>().Any(t => t.Text == folder.Name), "manager navigation reflects collection changes");
            var closedSample = host.Library.Create(); closedSample.Title = "Closed sample"; host.Library.Save(closedSample); host.Library.Move(closedSample, NoteState.Closed); closedSample.ShowId = true;
            Check(closedSample.ManagerTitle.StartsWith("id " + closedSample.Number + " Closed sample") && closedSample.Identifier == closedSample.Id, "closed note title exposes its sequence and keeps the guid identifier");
            var firstFolder = new Folder { Name = "Order A" }; var secondFolder = new Folder { Name = "Order B" }; var thirdFolder = new Folder { Name = "Order C" };
            host.Library.Catalog.Folders.Add(firstFolder); host.Library.Catalog.Folders.Add(secondFolder); host.Library.Catalog.Folders.Add(thirdFolder);
            var moveCollection = typeof(ManagerWindow).GetMethod("MoveCollectionItem", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic);
            moveCollection.Invoke(manager, new object[] { "folders", thirdFolder.Id, firstFolder, 2 });
            Check(host.Library.Catalog.Folders.IndexOf(firstFolder) < host.Library.Catalog.Folders.IndexOf(thirdFolder) && host.Library.Catalog.Folders.IndexOf(thirdFolder) < host.Library.Catalog.Folders.IndexOf(secondFolder), "folder drag reorders siblings");
            moveCollection.Invoke(manager, new object[] { "folders", thirdFolder.Id, secondFolder, 1 });
            Check(thirdFolder.ParentId == secondFolder.Id, "folder drop inside sets parent");
            moveCollection.Invoke(manager, new object[] { "folders", secondFolder.Id, thirdFolder, 1 });
            Check(secondFolder.ParentId != thirdFolder.Id, "folder drag rejects cyclic nesting");
            var firstStack = new NoteStack { Name = "Order stack A" }; var secondStack = new NoteStack { Name = "Order stack B" };
            host.Library.Catalog.Stacks.Add(firstStack); host.Library.Catalog.Stacks.Add(secondStack);
            moveCollection.Invoke(manager, new object[] { "stacks", secondStack.Id, firstStack, 0 });
            Check(host.Library.Catalog.Stacks.IndexOf(secondStack) < host.Library.Catalog.Stacks.IndexOf(firstStack), "stack drag reorders collection");
            var visibleAttached = host.Library.Create(); visibleAttached.Title = "Visible attached and stacked"; visibleAttached.Attachment = new Attachment(); visibleAttached.StackId = firstStack.Id; host.Library.Save(visibleAttached);
            Field<System.Collections.Generic.HashSet<string>>(host, "attachedVisible").Add(visibleAttached.Id);
            visibleAttached.CreatedUtc = visibleAttached.ModifiedUtc.AddDays(-10); visibleAttached.StateUtc = visibleAttached.ModifiedUtc.AddDays(-5);
            SelectCategory(categories, 3); manager.Refresh();
            Check(listing.Items.Cast<Note>().Any(n => n.Id == visibleAttached.Id), "attachment category includes currently visible attached notes");
            Check(visibleAttached.DateLabel == Ui.Text("修改于") + " " + visibleAttached.ModifiedUtc.ToLocalTime().ToString("yyyy-MM-dd HH:mm"), "manager date always identifies the modified timestamp");
            SelectCategory(categories, 1); manager.Refresh(); Check(listing.Items.Cast<Note>().All(n => n.Id != visibleAttached.Id), "desktop category still excludes attached and stacked notes");
            SelectCategory(categories, 0); manager.Refresh();
            var homeTexts = Descendants((DependencyObject)Field<System.Windows.Controls.ScrollViewer>(manager, "homeView").Content).OfType<System.Windows.Controls.TextBlock>().ToArray();
            Check(new[] { Ui.Text("桌面"), Ui.Text("堆叠"), Ui.Text("附着") }.All(label => homeTexts.Any(t => t.Text == label && t.FontSize == 14)), "home dashboard keeps category labels visible");
            Check(homeTexts.Any(t => t.Text == Ui.Text("合计：") + host.Library.Notes.Count), "home total counts each note once across overlapping categories");
            var firstOrderTag = new Tag { Name = "Order tag A" }; var secondOrderTag = new Tag { Name = "Order tag B" };
            host.Library.Catalog.Tags.Add(firstOrderTag); host.Library.Catalog.Tags.Add(secondOrderTag);
            moveCollection.Invoke(manager, new object[] { "tags", firstOrderTag.Id, secondOrderTag, 2 });
            Check(host.Library.Catalog.Tags.IndexOf(secondOrderTag) < host.Library.Catalog.Tags.IndexOf(firstOrderTag), "tag drag reorders collection");
            var searchTag = new Tag { Name = "search-tag", Color = "#00AA00" }; host.Library.Catalog.Tags.Add(searchTag);
            var storedHit = host.Library.Create(); storedHit.Title = "ScopeHit stored"; host.Library.Save(storedHit); host.Library.Move(storedHit, NoteState.Stored, firstFolder.Id);
            var desktopHit = host.Library.Create(); desktopHit.Title = "ScopeHit desktop"; desktopHit.Tags.Add(searchTag.Id); host.Library.Save(desktopHit); host.Sync();
            SelectCategory(categories, 10); Field<System.Windows.Controls.TextBox>(manager, "search").Text = "ScopeHit"; manager.Refresh();
            Check(listing.Items.Cast<Note>().Any(n => n.Id == storedHit.Id) && listing.Items.Cast<Note>().Any(n => n.Id == desktopHit.Id), "search includes stored and desktop notes by default");
            host.Library.Catalog.Settings.SearchStored = false; manager.Refresh();
            Check(listing.Items.Cast<Note>().All(n => n.Id != storedHit.Id) && listing.Items.Cast<Note>().Any(n => n.Id == desktopHit.Id), "search scope excludes unchecked stored notes");
            host.Library.Catalog.Settings.SearchStored = true; host.Library.Catalog.Settings.SearchTagFilter = new System.Collections.Generic.List<string> { searchTag.Id }; manager.Refresh();
            Check(listing.Items.Cast<Note>().All(n => n.Id != storedHit.Id) && listing.Items.Cast<Note>().Any(n => n.Id == desktopHit.Id), "search tag filter narrows results");
            host.Library.Catalog.Settings.SearchTagFilter.Clear(); manager.Refresh();
            var findBar = Field<System.Windows.Controls.Border>(manager, "findBar");
            var resetButton = Descendants(findBar).OfType<System.Windows.Controls.Button>().Single(b => System.Windows.Automation.AutomationProperties.GetName(b) == Ui.Text("重置搜索"));
            Check(resetButton.Content is System.Windows.Controls.TextBlock && !Descendants(findBar).OfType<System.Windows.Controls.Button>().Any(b => b.Content?.ToString() == "重置搜索"), "find bar replaces the close X with a reset icon");
            resetButton.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Button.ClickEvent));
            Check(Field<System.Windows.Controls.TextBox>(manager, "search").Text == "" && host.Library.Catalog.Settings.SearchStored && host.Library.Catalog.Settings.SearchContent, "find bar reset restores search scopes");
            var tagDialogType = typeof(ManagerWindow).Assembly.GetType("DeskPins.App.SearchTagWindow");
            var tagDialog = (Window)Activator.CreateInstance(tagDialogType, new object[] { host, new System.Collections.Generic.List<string>() });
            Check(Descendants((DependencyObject)tagDialog.Content).OfType<System.Windows.Controls.Button>().Any(b => b.Content.ToString() == "应用标签"), "search tag filter dialog exposes filter actions");
            SelectCategory(categories, 6); manager.Refresh();
            var calendarHost = Field<System.Windows.Controls.Border>(manager, "calendarHost");
            var dayButtons = Descendants(calendarHost).OfType<System.Windows.Controls.Button>().Where(b => b.Tag is DateTime).ToList();
            Check(dayButtons.Count == DateTime.DaysInMonth(DateTime.Today.Year, DateTime.Today.Month), "calendar renders every day of the selected month");
            Check(!Descendants(calendarHost).OfType<System.Windows.Controls.ScrollViewer>().Any(), "calendar month fits without an internal scrollbar");
            SelectCategory(categories, 8); manager.Refresh();
            var imageNote = host.Library.Create(NoteKind.Image); host.Sync(); var imageWindow = host.Windows[imageNote.Id];
            host.Library.Catalog.Settings.Styles[1].Color = "#123456"; host.Library.Catalog.Settings.Styles[1].Topmost = true; imageWindow.ApplyStyle(1);
            Check(host.Library.Repository.LoadMetadata().Single(x => x.Id == imageNote.Id).Color == "#123456", "image note style persists immediately");
            Check(imageWindow.Topmost, "style applies topmost to live window");
            imageWindow.Toggle("top"); Check(!imageWindow.Topmost, "topmost toggle updates live window");
            imageNote.Title = "Changed window title"; host.Library.Save(imageNote); host.Sync(); Check(imageWindow.Title.EndsWith("Changed window title"), "window title reflects note rename");
            imageWindow.ImageEditor.Selection = new Rect(200, 100, 20, 20); imageWindow.ImageEditor.ResizeImage(30, 20); imageWindow.ImageEditor.Undo(); imageWindow.ImageEditor.Undo(true);
            Check(imageWindow.ImageEditor.Selection.IsEmpty, "image undo clears stale selection bounds");
            var textNote = host.Library.Create(); host.Sync(); var textWindow = host.Windows[textNote.Id]; textWindow.TextEditor.InsertText("latest unflushed text"); textWindow.TextEditor.Selection.Select(textWindow.TextEditor.Document.ContentEnd, textWindow.TextEditor.Document.ContentEnd);
            Check(textWindow.TextEditor.SelectedPlainText.Contains("latest unflushed text"), "plain copy source uses current editor content");
            host.Library.Catalog.Settings.Shortcuts["copy"] = "";
            Check(host.ShortcutFor("copy") == "" && host.ActionFor(System.Windows.Input.Key.C, System.Windows.Input.ModifierKeys.Control) == null, "empty shortcut disables dispatch");
            host.Library.Catalog.Settings.Shortcuts["copy"] = "Q";
            Check(host.ShortcutFor("copy") == "Q" && host.ActionFor(System.Windows.Input.Key.Q, System.Windows.Input.ModifierKeys.None) == "copy", "plain letter shortcut parses");
            host.Library.Catalog.Settings.Shortcuts["copy"] = "Ctrl+Alt+C";
            var textMenu = (System.Windows.Controls.ContextMenu)typeof(NoteWindow).GetMethod("TextMenu", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance).Invoke(textWindow, null);
            Check(((System.Windows.Controls.MenuItem)textMenu.Items[1]).InputGestureText == "Ctrl+Alt+C" && host.ActionFor(System.Windows.Input.Key.C, System.Windows.Input.ModifierKeys.Control | System.Windows.Input.ModifierKeys.Alt) == "copy", "menu shortcut matches configured keyboard action"); host.Library.Catalog.Settings.Shortcuts.Remove("copy");
            var textMenuItems = MenuItems(textMenu.Items).Select(m => m.Header.ToString()).ToArray();
            Check(textMenuItems.Contains(Ui.Text("设置全文格式…")) && new[] { "段落", "插入", "项目符号", "插入链接…" }.All(label => textMenuItems.Contains(Ui.Text(label))), "text context menu groups format, paragraph and insertion actions");
            Check(textWindow.TextEditor.IsInactiveSelectionHighlightEnabled, "text selection stays highlighted when the context menu takes focus");
            Check(textMenuItems.Contains("Markdown") && new[] { Ui.Text("标题") + " 1", Ui.Text("正文"), Ui.Text("粗体"), Ui.Text("行内代码"), Ui.Text("引用"), Ui.Text("任务列表"), Ui.Text("代码块"), Ui.Text("插入水平线"), Ui.Text("应用 Markdown 到所选文字"), Ui.Text("粘贴 Markdown"), Ui.Text("复制为 Markdown") }.All(label => textMenuItems.Contains(label)), "text context menu exposes every markdown format action");
            textWindow.TextEditor.Selection.Select(textWindow.TextEditor.Document.ContentStart, textWindow.TextEditor.Document.ContentEnd);
            textMenu = (System.Windows.Controls.ContextMenu)typeof(NoteWindow).GetMethod("TextMenu", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance).Invoke(textWindow, null);
            Check(MenuItems(textMenu.Items).Any(m => m.Header.ToString() == Ui.Text("设置所选文字格式…")), "text context menu switches to selected-text formatting");
            var formatEditor = new TextEditor(); formatEditor.Document.Blocks.Clear(); var formatParagraph = new System.Windows.Documents.Paragraph();
            var plainRun = new System.Windows.Documents.Run("plain") { FontSize = 12 }; var boldRun = new System.Windows.Documents.Run("bold") { FontSize = 20, FontWeight = FontWeights.Bold };
            formatParagraph.Inlines.Add(plainRun); formatParagraph.Inlines.Add(boldRun); formatEditor.Document.Blocks.Add(formatParagraph); formatEditor.SelectAll();
            var formatDialog = new TextFormatWindow(formatEditor); Check(formatDialog.Title == Ui.Text("设置所选文字格式") && Field<System.Windows.Controls.CheckBox>(formatDialog, "boldBox").IsChecked == null, "format dialog exposes mixed selection state"); Layout(formatDialog, 540, 560, "text-format-mixed");
            Check(formatDialog.ApplyChanges() && plainRun.FontSize == 12 && boldRun.FontSize == 20 && plainRun.FontWeight == FontWeights.Normal && boldRun.FontWeight == FontWeights.Bold, "unchanged mixed format dialog preserves every original value");
            Field<System.Windows.Controls.TextBox>(formatDialog, "sizeBox").Text = "16"; Descendants((DependencyObject)formatDialog.Content).OfType<System.Windows.Controls.Button>().Single(b => b.Content?.ToString() == Ui.Text("取消")).RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
            Check(plainRun.FontSize == 12 && boldRun.FontSize == 20, "format dialog cancel discards pending changes");
            Field<System.Windows.Controls.TextBox>(formatDialog, "sizeBox").Text = "9.5"; Check(!formatDialog.ApplyChanges() && plainRun.FontSize == 12 && boldRun.FontSize == 20, "format dialog rejects decimal size without modifying content");
            Field<System.Windows.Controls.TextBox>(formatDialog, "sizeBox").Text = "18"; var formatBold = Field<System.Windows.Controls.CheckBox>(formatDialog, "boldBox"); formatBold.IsChecked = false; formatBold.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent)); formatBold.IsChecked = false; var unified = formatDialog.ApplyChanges(); Check(unified && plainRun.FontSize == 18 && boldRun.FontSize == 18, "format dialog explicitly unifies integer size"); Check(plainRun.FontWeight == FontWeights.Normal && boldRun.FontWeight == FontWeights.Normal, "format dialog explicitly unifies bold style");
            formatEditor.SelectAll(); formatEditor.Format("strike"); var decorationDialog = new TextFormatWindow(formatEditor); var underlineBox = Field<System.Windows.Controls.CheckBox>(decorationDialog, "underlineBox"); underlineBox.IsChecked = true; underlineBox.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent)); underlineBox.IsChecked = true; Check(decorationDialog.ApplyChanges(), "format dialog applies underline");
            Check(formatParagraph.Inlines.OfType<System.Windows.Documents.Run>().All(r => r.TextDecorations != null && r.TextDecorations.Any(d => d.Location == System.Windows.TextDecorationLocation.Underline) && r.TextDecorations.Any(d => d.Location == System.Windows.TextDecorationLocation.Strikethrough)), "underline preserves existing strikethrough");
            var formatNote = new Note { FontName = "Verdana", FontSize = 10 }; formatEditor.Write(formatNote); var formatReloaded = new TextEditor(); formatReloaded.Read(formatNote); formatReloaded.SelectAll();
            Check(formatReloaded.Selection.GetPropertyValue(System.Windows.Documents.TextElement.FontSizeProperty) is double && (double)formatReloaded.Selection.GetPropertyValue(System.Windows.Documents.TextElement.FontSizeProperty) == 18, "formatted integer size survives RTF round trip");
            formatEditor.Selection.Select(plainRun.ContentStart, plainRun.ContentEnd); var isolatedDialog = new TextFormatWindow(formatEditor); Field<System.Windows.Controls.TextBox>(isolatedDialog, "sizeBox").Text = "22"; Check(isolatedDialog.ApplyChanges() && plainRun.FontSize == 22 && boldRun.FontSize == 18, "format dialog only modifies the selected text");
            var noSelectionEditor = new TextEditor(); noSelectionEditor.InsertText("whole document"); noSelectionEditor.CaretPosition = noSelectionEditor.Document.ContentStart; var wholeDialog = new TextFormatWindow(noSelectionEditor); Check(wholeDialog.Title == Ui.Text("设置全文格式"), "format dialog targets the whole document without a selection");
            Ui.LoadLanguage("en-US"); var englishFormatDialog = new TextFormatWindow(noSelectionEditor); Check(englishFormatDialog.Title == "Format all text" && Descendants((DependencyObject)englishFormatDialog.Content).OfType<System.Windows.Controls.TextBlock>().Any(t => t.Text == "Font size (px)"), "format dialog translates title and font size label"); Layout(englishFormatDialog, 540, 560, "text-format-en"); Ui.LoadLanguage("zh-CN");
            var decimalNote = new Note { FontName = "Verdana", FontSize = 10.6, PlainText = "decimal" }; var decimalEditor = new TextEditor(); decimalEditor.Read(decimalNote); decimalEditor.SelectAll(); Check((double)decimalEditor.Selection.GetPropertyValue(System.Windows.Documents.TextElement.FontSizeProperty) == 11, "editor normalizes loaded font size to integer pixels");
            host.Library.Catalog.Settings.DefaultFontName = "Consolas"; host.Library.Catalog.Settings.DefaultFontSize = 17; host.Library.Catalog.Settings.Styles[0].FontName = "Arial"; host.Library.Catalog.Settings.Styles[0].FontSize = 30;
            var desktopDefault = host.Library.Create(); Check(desktopDefault.FontName == "Consolas" && desktopDefault.FontSize == 17 && desktopDefault.Scrollbar, "desktop note creation uses configured default font, size and scroll mode");
            host.Library.Catalog.Settings.DefaultScrollbar = false; var noScrollNote = host.Library.Create(); Check(!noScrollNote.Scrollbar, "new note scroll mode follows the default setting"); host.Library.Catalog.Settings.DefaultScrollbar = true;
            var managerCount = host.Library.Notes.Count; typeof(ManagerWindow).GetMethod("NewNoteForSelection", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance).Invoke(manager, null);
            var managerDefault = host.Library.Notes.Values.OrderByDescending(n => n.CreatedUtc).First(); Check(host.Library.Notes.Count == managerCount + 1 && managerDefault.FontName == "Consolas" && managerDefault.FontSize == 17, "manager note creation uses the same default font and size");
            host.Library.Catalog.Settings.DefaultFontName = "Verdana"; host.Library.Catalog.Settings.DefaultFontSize = 12;
            var noteMenu = (System.Windows.Controls.ContextMenu)typeof(NoteWindow).GetMethod("Menu", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance).Invoke(textWindow, null);
            var noteMenuHeaders = noteMenu.Items.OfType<System.Windows.Controls.MenuItem>().Select(m => m.Header.ToString()).ToList();
            Check(noteMenuHeaders.IndexOf(Ui.Text("新建便签")) >= 0 && noteMenuHeaders.IndexOf(Ui.Text("管理便签…")) > noteMenuHeaders.IndexOf(Ui.Text("新建便签")), "note menu adds New note above Manage notes");
            Check(noteMenuHeaders.Contains(Ui.Text("属性…")), "note menu exposes note properties");
            var propertiesDialog = new NotePropertiesWindow(host, closedSample, null);
            var propertyValues = Descendants((DependencyObject)propertiesDialog.Content).OfType<System.Windows.Controls.TextBox>().Select(t => t.Text).ToArray();
            Check(propertyValues.Contains(closedSample.Number.ToString()) && propertyValues.Contains(closedSample.Id), "note properties expose sequence and guid identifier");
            var allNoteMenuItems = MenuItems(noteMenu.Items).Select(m => m.Header.ToString()).ToArray();
            Check(new[] { "整理到", "显示与行为", "导出与传输", "存入文件夹", "放入堆叠", "点击穿透", "自动调整高度时固定底边", "保存为…", "打印…", "设置皮肤…" }.All(allNoteMenuItems.Contains), "note menu groups advanced actions without removing operations");
            Check(noteMenuHeaders.Contains(Ui.Text("Solo")) && noteMenuHeaders.IndexOf(Ui.Text("Solo")) == noteMenuHeaders.IndexOf(Ui.Text("锁定内容")) + 1, "note menu exposes Solo at top level next to pin, roll and lock");
            Check(!allNoteMenuItems.Contains(Ui.Text("仅显示此便签")) && MenuItems(noteMenu.Items).Any(m => m.Header.ToString() == Ui.Text("Solo") && m.InputGestureText == "Ctrl+Shift+Y"), "Solo menu replaces the old behavior submenu item and shows its shortcut");
            Check(host.ShortcutFor("solo") == "Ctrl+Shift+Y" && host.ActionFor(System.Windows.Input.Key.Y, System.Windows.Input.ModifierKeys.Control | System.Windows.Input.ModifierKeys.Shift) == "solo", "solo shortcut dispatches the solo action");
            Check(!noteMenuHeaders.Any(h => h.Contains("Ghost") || h.Contains("Stand")), "note menu top level avoids unrelated implementation jargon");
            Check(MenuItems(noteMenu.Items).Any(m => m.Header.ToString() == Ui.Text("设置皮肤…") && m.InputGestureText == host.ShortcutFor("skin")), "grouped note actions retain configured shortcuts");
            Check(Ui.TextOn("#777777") == System.Windows.Media.Brushes.Black && Ui.TextOn("#747474") == System.Windows.Media.Brushes.White && Ui.TextOn("#FFFFFF") == System.Windows.Media.Brushes.Black && Ui.TextOn("#000000") == System.Windows.Media.Brushes.White, "note foreground selection follows WCAG contrast");
            var titleBar = Field<System.Windows.Controls.Border>(textWindow, "title");
            Check(((System.Windows.Media.SolidColorBrush)titleBar.Background).Color.ToString() == "#FF6B6B6B", "inactive note title uses contrast-safe background");
            var opacityMenu = noteMenu.Items.OfType<System.Windows.Controls.MenuItem>().First(m => m.Header.ToString() == "不透明度");
            opacityMenu.Items.OfType<System.Windows.Controls.MenuItem>().First(m => m.Header.ToString() == "50%").RaiseEvent(new RoutedEventArgs(System.Windows.Controls.MenuItem.ClickEvent));
            Check(textNote.Opacity == .5, "opacity menu saves the chosen value");
            Check(Math.Abs(textWindow.Opacity - .5) < .01, "opacity menu updates the live window opacity");
            var applyOpacity = typeof(NoteWindow).GetMethod("ApplyOpacity", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance);
            textWindow.Opacity = 1;
            applyOpacity.Invoke(textWindow, null);
            Check(Math.Abs(textWindow.Opacity - .5) < .01, "opacity stays at the saved value regardless of focus");
            opacityMenu.Items.OfType<System.Windows.Controls.MenuItem>().First(m => m.Header.ToString() == "100%").RaiseEvent(new RoutedEventArgs(System.Windows.Controls.MenuItem.ClickEvent));
            Check(textNote.Opacity == 1, "opacity menu can restore full opacity");
            var opacityProbe = new Window { WindowStyle = WindowStyle.None, AllowsTransparency = true, Width = 10, Height = 10, Opacity = .5, ShowInTaskbar = false, ShowActivated = false, Left = -10000, Top = -10000 };
            opacityProbe.Show();
            var opacityHandle = new WindowInteropHelper(opacityProbe).Handle;
            Check((GetWindowLongPtr(opacityHandle, -20).ToInt64() & 0x80000L) != 0, "transparent note window uses layered opacity");
            Native.SetGhost(opacityProbe, true);
            Check((GetWindowLongPtr(opacityHandle, -20).ToInt64() & 0x20L) != 0 && (GetWindowLongPtr(opacityHandle, -20).ToInt64() & 0x80000L) != 0, "ghost keeps layered transparency");
            Native.SetGhost(opacityProbe, false);
            Check((GetWindowLongPtr(opacityHandle, -20).ToInt64() & 0x20L) == 0 && (GetWindowLongPtr(opacityHandle, -20).ToInt64() & 0x80000L) != 0, "non-ghost keeps layered transparency");
            opacityProbe.Close();
            var spacingEditor = new TextEditor(); new System.Windows.Documents.TextRange(spacingEditor.Document.ContentStart, spacingEditor.Document.ContentEnd).Text = "abc\ndef\nabc\ndef";
            Check(spacingEditor.Document.Blocks.OfType<System.Windows.Documents.Paragraph>().All(p => p.Margin == new Thickness(0)), "text editor removes paragraph auto margins");
            var spacingNote = new Note(); spacingEditor.Write(spacingNote); var spacingReloaded = new TextEditor(); spacingReloaded.Read(spacingNote);
            Check(spacingReloaded.Document.Blocks.OfType<System.Windows.Documents.Paragraph>().All(p => p.Margin == new Thickness(0)), "loaded text keeps compact paragraph spacing");
            var rich = new TextEditor(); rich.Document.Blocks.Clear(); var paragraph = new System.Windows.Documents.Paragraph(); paragraph.Inlines.Add(new System.Windows.Documents.Run("mixed ")); paragraph.Inlines.Add(new System.Windows.Documents.Run("format") { FontWeight = FontWeights.Bold }); paragraph.Inlines.Add(new System.Windows.Documents.Run(" search")); rich.Document.Blocks.Add(paragraph);
            Check(rich.Find("mixed format") && rich.Selection.Text == "mixed format", "find spans differently formatted runs");
            var embedded = new TextEditor(); embedded.InsertText("Image inside text: "); embedded.InsertImage(imageWindow.ImageEditor.Image); var saved = new Note(); embedded.Write(saved); var reloaded = new TextEditor(); reloaded.Read(saved);
            Check(Descendants(reloaded.Document).OfType<System.Windows.Controls.Image>().Any(), "embedded text image survives RTF save and reload");
            rich.Selection.Select(rich.Document.ContentEnd, rich.Document.ContentEnd); Check(rich.Find("mixed format"), "find wraps after document end");
            var jpegEditor = new ImageEditor { SaveFormat = "JPEG" }; jpegEditor.Read(new byte[0]); var jpegBytes = jpegEditor.Bytes(); Check(jpegBytes.Length > 2 && jpegBytes[0] == 0xFF && jpegBytes[1] == 0xD8, "image note save format follows settings");
            var canvas = new ImageEditor(); canvas.Read(new byte[0]); byte[] blank = canvas.Bytes(); int changes = 0; canvas.Changed += () => changes++;            canvas.BeginStroke(new Point(10, 10)); canvas.ContinueStroke(new Point(25, 25)); canvas.CancelEdit(); Check(canvas.Bytes().SequenceEqual(blank) && changes == 0, "cancel restores incomplete image stroke");
            canvas.BeginStroke(new Point(10, 10)); canvas.ContinueStroke(new Point(25, 25)); canvas.Locked = true; Check(canvas.Bytes().SequenceEqual(blank), "locking canvas cancels incomplete stroke"); canvas.Locked = false;
            canvas.BeginStroke(new Point(10, 10)); canvas.CommitStroke(new Point(10, 10)); Check(!canvas.Bytes().SequenceEqual(blank) && changes == 1, "single pen click draws a dot"); canvas.Undo(); Check(canvas.Bytes().SequenceEqual(blank), "committed stroke undo restores image"); canvas.Undo(true);
            canvas.Tool = ImageTool.Select; canvas.BeginStroke(new Point(0, 0)); canvas.CommitStroke(new Point(250, 160)); Check(canvas.Selection.Width == 250 && canvas.Selection.Height == 160 && changes == 3, "selection reaches image edges without content change"); canvas.Undo(); Check(canvas.Bytes().SequenceEqual(blank), "selection does not consume drawing undo");
            var settings = new Settings(); settings.Normalize(); settings.Shortcuts["new"] = "Ctrl+C"; Throws(() => host.ValidateSettings(settings), "shortcut conflicts with defaults rejected"); settings.Shortcuts.Clear(); settings.Shortcuts["new"] = "Q"; host.ValidateSettings(settings); settings.Shortcuts.Clear(); settings.GlobalNewKey = "Q"; settings.GlobalToggleKey = settings.GlobalManageKey = ""; Throws(() => host.ValidateSettings(settings), "plain global shortcut rejected"); settings.GlobalNewKey = settings.GlobalToggleKey = "Ctrl+Alt+N"; Throws(() => host.ValidateSettings(settings), "duplicate global shortcuts rejected"); settings.GlobalToggleKey = "invalid shortcut"; Throws(() => host.ValidateSettings(settings), "invalid global shortcut rejected before saving"); settings.GlobalNewKey = settings.GlobalToggleKey = ""; settings.TomorrowHour = 24; Throws(() => host.ValidateSettings(settings), "invalid tomorrow hour rejected before normalization");
            settings.ZoomMinFontSize = 20; settings.ZoomMaxFontSize = 10; Throws(() => host.ValidateSettings(settings), "reversed zoom font limits rejected"); settings.ZoomMinFontSize = 4.5; settings.ZoomMaxFontSize = 150; Throws(() => host.ValidateSettings(settings), "decimal zoom font limit rejected");
            settings.ZoomMinFontSize = 5; settings.DefaultFontSize = 10.5; Throws(() => host.ValidateSettings(settings), "decimal default note font size rejected"); settings.DefaultFontSize = 201; Throws(() => host.ValidateSettings(settings), "out-of-range default note font size rejected"); settings.DefaultFontSize = 10; settings.DefaultFontName = " "; Throws(() => host.ValidateSettings(settings), "blank default note font rejected"); settings.DefaultFontName = "Verdana";
            var snapNote = host.Library.Create(); host.Sync(); var snapWindow = host.Windows[snapNote.Id]; host.Select(snapNote, false);
            var workArea = SystemParameters.WorkArea;
            foreach (var other in host.Windows.Values.Where(w => w != snapWindow)) { other.Left = 10000; other.Top = 10000; }
            snapWindow.Left = workArea.Left + 4; snapWindow.Top = workArea.Top + 120;
            host.SnapAfterDrag(snapWindow, false);
            Check(Math.Abs(snapWindow.Left - workArea.Left) < .1 && Math.Abs(snapNote.Left - workArea.Left) < .1, "snap applies on drag release");
            snapWindow.Left = workArea.Left + 4; host.SnapAfterDrag(snapWindow, true);
            Check(Math.Abs(snapWindow.Left - (workArea.Left + 4)) < .1, "Alt suppresses release snap");
            LayoutTests(host, manager, first);
            manager.Close();
        }
        private static System.Collections.Generic.IEnumerable<System.Windows.Controls.MenuItem> MenuItems(System.Collections.IEnumerable items)
        {
            foreach (var item in items.OfType<System.Windows.Controls.MenuItem>())
            {
                yield return item;
                foreach (var child in MenuItems(item.Items)) yield return child;
            }
        }
        private static System.Collections.Generic.IEnumerable<DependencyObject> Descendants(DependencyObject root)
        {
            yield return root;
            foreach (var child in LogicalTreeHelper.GetChildren(root).OfType<DependencyObject>()) foreach (var descendant in Descendants(child)) yield return descendant;
        }
        private static System.Collections.Generic.IEnumerable<DependencyObject> VisualDescendants(DependencyObject root)
        {
            yield return root;
            for (int i = 0; i < System.Windows.Media.VisualTreeHelper.GetChildrenCount(root); i++) foreach (var descendant in VisualDescendants(System.Windows.Media.VisualTreeHelper.GetChild(root, i))) yield return descendant;
        }
        private static System.Collections.Generic.IEnumerable<System.Windows.Controls.TreeViewItem> TreeItems(System.Windows.Controls.ItemCollection items)
        {
            foreach (System.Windows.Controls.TreeViewItem item in items)
            {
                yield return item;
                foreach (var child in TreeItems(item.Items)) yield return child;
            }
        }
        private static FrameworkElement Layout(Window window, double width, double height, string name)
        {
            var root = (FrameworkElement)window.Content; window.Content = null;
            if (auditDirectory != null)
            {
                foreach (var text in Descendants(root).OfType<System.Windows.Controls.TextBlock>()) if (text.Text.IndexOf(Path.GetTempPath(), StringComparison.OrdinalIgnoreCase) >= 0) text.Text = text.Text.Replace(Path.GetTempPath(), "C:\\path\\to\\test-data\\");
            }
            root.Measure(new Size(width, height)); root.Arrange(new Rect(0, 0, width, height)); root.UpdateLayout();
            if (auditDirectory != null)
            {
                foreach (var text in Descendants(root).OfType<System.Windows.Controls.TextBlock>())
                    if (text.Text.IndexOf("DeskPins-tests-", StringComparison.OrdinalIgnoreCase) >= 0) text.Text = System.Text.RegularExpressions.Regex.Replace(text.Text, @"[A-Za-z]:[\\/].*?DeskPins-tests-[^\\/]+", @"C:\path\to\test-data", System.Text.RegularExpressions.RegexOptions.IgnoreCase);
                foreach (var box in Descendants(root).OfType<System.Windows.Controls.TextBox>().Where(b => b.IsReadOnly && b.Text.IndexOf("DeskPins-tests-", StringComparison.OrdinalIgnoreCase) >= 0)) box.Text = @"C:\path\to\test-data";
                root.UpdateLayout();
                Directory.CreateDirectory(auditDirectory); var bitmap = new System.Windows.Media.Imaging.RenderTargetBitmap((int)width, (int)height, 96, 96, System.Windows.Media.PixelFormats.Pbgra32);
                var drawing = new System.Windows.Media.DrawingVisual(); using (var dc = drawing.RenderOpen()) dc.DrawRectangle(System.Windows.Media.Brushes.White, null, new Rect(0, 0, width, height)); bitmap.Render(drawing); bitmap.Render(root);
                var encoder = new PngBitmapEncoder(); encoder.Frames.Add(BitmapFrame.Create(bitmap)); using (var file = File.Create(Path.Combine(auditDirectory, name + ".png"))) encoder.Save(file);
            }
            window.Content = root; return root;
        }
        private static void Pump(Window window) { window.Dispatcher.Invoke(new Action(() => { }), System.Windows.Threading.DispatcherPriority.ContextIdle); }
        private static void LayoutTests(AppHost host, ManagerWindow manager, Note note)
        {
            var categories = Field<System.Windows.Controls.ListBox>(manager, "categories"); var preview = Field<System.Windows.Controls.ContentControl>(manager, "preview"); var notes = Field<System.Windows.Controls.ListBox>(manager, "notes"); var homeView = Field<System.Windows.Controls.ScrollViewer>(manager, "homeView");
            foreach (var historical in new[] { NoteState.Closed, NoteState.Stored, NoteState.Sleeping })
            {
                var historicalNote = host.Library.Create(); host.Library.Move(historicalNote, historical);
                SelectCategory(categories, historical == NoteState.Closed ? 7 : historical == NoteState.Stored ? 8 : 4); manager.Refresh(); notes.SelectedItem = historicalNote;
                typeof(ManagerWindow).GetMethod("OpenSelected", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance).Invoke(manager, null);
                Check(historicalNote.State == historical, "viewing historical note does not restore " + historical);
                typeof(ManagerWindow).GetMethod("RestoreSelected", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance).Invoke(manager, null);
                Check(historicalNote.State == NoteState.Desktop, "explicit restore moves note to desktop " + historical); host.Library.Delete(historicalNote);
            }
            var persistFolder = new Folder { Name = "Persist folder" }; host.Library.Catalog.Folders.Add(persistFolder);
            var persistNote = host.Library.Create(); persistNote.Title = "Persist note"; host.Library.Move(persistNote, NoteState.Stored, persistFolder.Id); host.Library.SaveCatalog();
            var persistManager = new ManagerWindow(host);
            typeof(ManagerWindow).GetMethod("SelectCategory", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance).Invoke(persistManager, new object[] { 8 });
            typeof(ManagerWindow).GetField("folderFilter", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance).SetValue(persistManager, persistFolder.Id);
            typeof(ManagerWindow).GetMethod("BuildTree", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance).Invoke(persistManager, null);
            persistManager.Refresh();
            Field<System.Windows.Controls.ListBox>(persistManager, "notes").SelectedItem = persistNote;
            typeof(ManagerWindow).GetMethod("SaveManagerState", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance).Invoke(persistManager, null);
            Check(host.Library.Catalog.Settings.ManagerCategory == 8 && host.Library.Catalog.Settings.ManagerFolderFilter == persistFolder.Id && host.Library.Catalog.Settings.ManagerSelectedNoteId == persistNote.Id, "manager saves navigation state");
            var restoredManager = new ManagerWindow(host);
            var restoredCategory = Field<System.Windows.Controls.ListBox>(restoredManager, "categories").SelectedItem as System.Windows.Controls.ListBoxItem;
            Check(restoredCategory != null && (int)restoredCategory.Tag == 8 && Field<string>(restoredManager, "folderFilter") == persistFolder.Id && ReferenceEquals(Field<System.Windows.Controls.ListBox>(restoredManager, "notes").SelectedItem, persistNote), "manager restores stored folder and selected note");
            host.Library.Delete(persistNote); host.Library.Catalog.Folders.Remove(persistFolder); host.Library.SaveCatalog();
            var inlineNote = host.Library.Create(); inlineNote.Title = "Inline before"; host.Library.Save(inlineNote); host.Sync();
            SelectCategory(categories, 1); manager.Refresh(); notes.SelectedItem = inlineNote; Pump(manager);
            var inlineHost = (System.Windows.Controls.Panel)typeof(ManagerWindow).GetField("inlineTitleHost", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance).GetValue(manager);
            Check(inlineHost != null, "manager preview exposes inline title host");
            typeof(ManagerWindow).GetMethod("BeginInlineTitleEdit", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance).Invoke(manager, new object[] { inlineNote, inlineHost });
            var inlineBox = inlineHost.Children.OfType<System.Windows.Controls.TextBox>().FirstOrDefault();
            Check(inlineBox != null, "double-click title creates inline editor");
            inlineBox.Text = "Inline after"; inlineBox.RaiseEvent(new RoutedEventArgs(UIElement.LostFocusEvent));
            Check(inlineNote.Title == "Inline after", "inline title edit commits on focus loss");
            host.Library.Delete(inlineNote);
            var outlineColumn = Field<System.Windows.Controls.ColumnDefinition>(manager, "outlineColumn"); var listColumn = Field<System.Windows.Controls.ColumnDefinition>(manager, "listColumn");
            var getOutlineWidth = typeof(ManagerWindow).GetMethod("GetOutlineWidth", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance);
            host.Library.Catalog.Settings.ManagerOutlineWidths[2] = 250; host.Library.Catalog.Settings.ManagerListWidths[2] = 350;
            host.Library.Catalog.Settings.ManagerOutlineWidths[8] = 230; host.Library.Catalog.Settings.ManagerListWidths[8] = 320;
            SelectCategory(categories, 2); manager.Refresh();
            Check(outlineColumn.Width.IsAbsolute && Math.Abs(outlineColumn.Width.Value - 250) < .1 && Math.Abs(listColumn.Width.Value - 350) < .1, "manager restores stack pane widths");
            SelectCategory(categories, 8); manager.Refresh();
            Check(Math.Abs((double)getOutlineWidth.Invoke(manager, new object[] { 8 }) - 230) < .1 && Math.Abs(listColumn.Width.Value - 320) < .1, "manager restores stored pane widths separately");
            host.Library.Catalog.Settings.ManagerOutlineWidths[2] = 220; host.Library.Catalog.Settings.ManagerListWidths[2] = 340;
            host.Library.Catalog.Settings.ManagerOutlineWidths[8] = 220; host.Library.Catalog.Settings.ManagerListWidths[8] = 340; manager.Refresh();
            host.Library.Move(note, NoteState.Stored); SelectCategory(categories, 8); manager.Refresh(); notes.SelectedItem = note; Pump(manager);
            Layout(manager, 900, 520, "manager-minimum"); Check(notes.ActualWidth >= 200 && preview.ActualWidth >= 200, "manager minimum size keeps list and content usable");
            var managerEditor = Field<TextEditor>(manager, "editor"); managerEditor.Document.Blocks.Clear(); var managerParagraph = new System.Windows.Documents.Paragraph(); managerParagraph.Inlines.Add(new System.Windows.Documents.Run("small") { FontSize = 12 }); managerParagraph.Inlines.Add(new System.Windows.Documents.Run("large") { FontSize = 24 }); managerEditor.Document.Blocks.Add(managerParagraph); managerEditor.CaretPosition = managerEditor.Document.ContentStart;
            var managerFeedback = Field<System.Windows.Controls.TextBlock>(manager, "saveFeedback");
            var managerInfo = Descendants((DependencyObject)preview.Content).OfType<System.Windows.Controls.TextBlock>().First(t => t.Text.Contains(Ui.Text("修改时间")));
            Check(!managerInfo.Text.EndsWith("\n") && managerEditor.TranslatePoint(new Point(0, 0), (UIElement)preview.Content).Y - managerInfo.TranslatePoint(new Point(0, managerInfo.ActualHeight), (UIElement)preview.Content).Y < 18, "manager preview removes the blank area above note content");
            Check(managerFeedback.TranslatePoint(new Point(0, 0), (UIElement)preview.Content).Y >= managerEditor.TranslatePoint(new Point(0, managerEditor.ActualHeight), (UIElement)preview.Content).Y - .5, "manager save feedback appears below note content");
            host.Library.Catalog.Settings.ZoomMinFontSize = 1; host.Library.Catalog.Settings.ZoomMaxFontSize = 200; typeof(ManagerWindow).GetMethod("ZoomPreview", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance).Invoke(manager, new object[] { 120 });
            var managerTip = Descendants((DependencyObject)preview.Content).OfType<System.Windows.Controls.Border>().Single(b => object.Equals(b.Tag, "ManagerFontSizeTip")); var managerTipText = Descendants(managerTip).OfType<System.Windows.Controls.TextBlock>().Single(t => object.Equals(t.Tag, "ManagerFontSizeTipText"));
            Check(managerTip.Visibility == Visibility.Visible && managerTipText.Text == Ui.Text("字号：") + "13–25 px" && Field<bool>(manager, "dirty"), "manager Ctrl wheel zoom shows integer pixel range and queues save"); Layout(manager, 900, 520, "manager-font-size-tip");
            manager.FlushPending(note); Check(!Field<bool>(manager, "dirty"), "manager zoom saves through the existing editor pipeline");
            var managerPersisted = new TextEditor(); managerPersisted.Read(note); managerPersisted.Find("small"); var managerSmall = (double)managerPersisted.Selection.GetPropertyValue(System.Windows.Documents.TextElement.FontSizeProperty); managerPersisted.Find("large"); var managerLarge = (double)managerPersisted.Selection.GetPropertyValue(System.Windows.Documents.TextElement.FontSizeProperty);
            Check(managerSmall == 13 && managerLarge == 25, "manager zoom persists mixed integer pixel sizes");
            var treeView = Field<System.Windows.Controls.TreeView>(manager, "tree");
            var countRightEdges = Descendants((DependencyObject)treeView).OfType<System.Windows.Controls.TreeViewItem>().Select(node =>
            {
                var grid = node.Header as System.Windows.Controls.Grid; var number = grid == null ? null : grid.Children.OfType<System.Windows.Controls.TextBlock>().LastOrDefault();
                return number == null ? double.NaN : number.TranslatePoint(new Point(number.ActualWidth, 0), treeView).X;
            }).Where(value => !double.IsNaN(value)).ToArray();
            Check(countRightEdges.Length >= 3 && countRightEdges.Max() - countRightEdges.Min() < 1, "manager tree counts align across folder depths");
            var listActionNames = new[] { "新建便签", "查看 / 编辑", "恢复到桌面", "关闭便签（可恢复）" };
            var listActions = Descendants((DependencyObject)Field<System.Windows.Controls.Border>(manager, "listHost")).OfType<System.Windows.Controls.Button>().Where(b => listActionNames.Contains(System.Windows.Automation.AutomationProperties.GetName(b))).ToArray();
            Check(listActions.Length == 4 && listActions.All(b => b.Content is System.Windows.Controls.TextBlock && b.Width == 32 && b.Height == 30), "manager list actions are uniform icon buttons");
            Check(listActions.Select(b => b.TranslatePoint(new Point(0, 0), (UIElement)manager.Content).Y).Distinct().Count() == 1, "manager list icons share one row");
            var outlineActionNames = new[] { "新建…", "属性…", "删除" };
            var outlineActions = Descendants((DependencyObject)Field<System.Windows.Controls.Border>(manager, "outlineHost")).OfType<System.Windows.Controls.Button>().Where(b => outlineActionNames.Contains(System.Windows.Automation.AutomationProperties.GetName(b))).ToArray();
            Check(outlineActions.Length == 3 && outlineActions.All(b => b.Content is System.Windows.Controls.TextBlock && b.Width == 32) && outlineActions.Select(b => b.TranslatePoint(new Point(0, 0), (UIElement)manager.Content).Y).Distinct().Count() == 1, "manager collection tools align as icon buttons");
            var previewActionNames = new[] { "重试保存", "设置标题…", "属性…", "恢复到桌面" };
            var previewActions = Descendants((DependencyObject)Field<System.Windows.Controls.Border>(manager, "previewHost")).OfType<System.Windows.Controls.Button>().Where(b => previewActionNames.Contains(System.Windows.Automation.AutomationProperties.GetName(b))).ToArray();
            Check(previewActions.Length == 4 && previewActions.All(b => b.Content is System.Windows.Controls.TextBlock) && previewActions.Select(b => b.TranslatePoint(new Point(0, 0), (UIElement)manager.Content).Y).Distinct().Count() == 1, "manager preview actions align as icon buttons");
            var countBlock = Field<System.Windows.Controls.TextBlock>(manager, "count"); var orderBox = Field<System.Windows.Controls.ComboBox>(manager, "order"); var headingBlock = Field<System.Windows.Controls.TextBlock>(manager, "heading");
            var headingBottom = headingBlock.TranslatePoint(new Point(0, headingBlock.ActualHeight), (UIElement)manager.Content).Y;
            var countBottom = countBlock.TranslatePoint(new Point(0, countBlock.ActualHeight), (UIElement)manager.Content).Y;
            Check(Math.Abs(headingBottom - countBottom) < 3, "manager count shares the category title row");
            var actionCenter = listActions[0].TranslatePoint(new Point(0, listActions[0].ActualHeight / 2), (UIElement)manager.Content).Y;
            var orderCenter = orderBox.TranslatePoint(new Point(0, orderBox.ActualHeight / 2), (UIElement)manager.Content).Y;
            Check(Math.Abs(actionCenter - orderCenter) < 2, "manager list actions and sort selector share a row");
            var orderRight = orderBox.TranslatePoint(new Point(orderBox.ActualWidth, 0), (UIElement)manager.Content).X;
            var listRight = Field<System.Windows.Controls.Border>(manager, "listHost").TranslatePoint(new Point(Field<System.Windows.Controls.Border>(manager, "listHost").ActualWidth, 0), (UIElement)manager.Content).X;
            Check(orderBox.ActualWidth > 0 && orderRight <= listRight + .5, "sort selector stays inside the list header");
            Check(orderBox.Width >= 80 && orderBox.Width <= 96, "sort selector width adapts to its longest label");
            orderBox.ApplyTemplate(); Check(System.Windows.Media.VisualTreeHelper.GetChildrenCount(orderBox) > 0 && orderBox.Template.FindName("PART_Popup", orderBox) is System.Windows.Controls.Primitives.Popup, "sort selector uses the themed flat template with a dropdown popup");
            Layout(manager, 1180, 720, "manager-default"); Check(notes.ActualWidth >= 200 && preview.ActualWidth > 300, "manager content grows with window");
            Check(Field<System.Windows.Controls.Border>(manager, "outlineHost").ActualWidth > outlineColumn.MinWidth + 50, "manager outline fills spare width instead of staying fixed");
            var outlineHost = Field<System.Windows.Controls.Border>(manager, "outlineHost"); var listHost = Field<System.Windows.Controls.Border>(manager, "listHost");
            var outlineBefore = outlineHost.ActualWidth; var listBefore = listHost.ActualWidth; var previewBefore = preview.ActualWidth;
            var resizeOutline = typeof(ManagerWindow).GetMethod("ResizeOutlinePane", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance);
            resizeOutline.Invoke(manager, new object[] { -1000d }); manager.UpdateLayout();
            var draggedOutline = outlineHost.ActualWidth; var draggedList = listHost.ActualWidth;
            Check(draggedOutline >= 99.5 && Math.Abs(draggedOutline + draggedList - outlineBefore - listBefore) < .5 && Math.Abs(preview.ActualWidth - previewBefore) < .5, "first splitter stops at 100px and leaves the second splitter and preview fixed");
            typeof(ManagerWindow).GetMethod("Refresh", System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Instance).Invoke(manager, null); manager.UpdateLayout();
            Check(Math.Abs(outlineHost.ActualWidth - draggedOutline) < .5 && Math.Abs(listHost.ActualWidth - draggedList) < .5 && Math.Abs(preview.ActualWidth - previewBefore) < .5, "dragged splitter widths survive the catalog refresh");
            typeof(ManagerWindow).GetMethod("SavePaneWidths", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance).Invoke(manager, null);
            Check(Math.Abs(host.Library.Catalog.Settings.ManagerOutlineWidths[8] - draggedOutline) < .5, "a 100px outline width is persisted");
            resizeOutline.Invoke(manager, new object[] { 1000d }); manager.UpdateLayout();
            Check(outlineHost.ActualWidth <= 420.5, "first splitter keeps its upper bound");
            host.Library.Catalog.Settings.ManagerOutlineWidths[8] = 220; host.Library.Catalog.Settings.ManagerListWidths[8] = 340;
            SelectCategory(categories, 2); manager.Refresh(); SelectCategory(categories, 8); manager.Refresh();
            notes.SelectedItem = note; manager.UpdateLayout(); var categoryOutlineWidth = outlineHost.ActualWidth; var categoryListWidth = listHost.ActualWidth;
            var desktopNote = host.Library.Notes.Values.FirstOrDefault(n => n.State == NoteState.Desktop && n.StackId == "" && n.Attachment == null);
            SelectCategory(categories, 1); manager.Refresh(); if (desktopNote != null) notes.SelectedItem = desktopNote;
            SelectCategory(categories, 8); manager.Refresh(); manager.UpdateLayout();
            Check(ReferenceEquals(notes.SelectedItem, note), "manager restores per-category note selection");
            Check(Math.Abs(outlineHost.ActualWidth - categoryOutlineWidth) < .5 && Math.Abs(listHost.ActualWidth - categoryListWidth) < .5, "manager restores per-category pane widths");
            var reminder = new ScheduleWindow(host, note, true, true); var controls = Descendants((DependencyObject)reminder.Content).ToArray(); var combos = controls.OfType<System.Windows.Controls.ComboBox>().ToArray();
            combos[0].SelectedIndex = 1; var relativeMinutes = controls.OfType<System.Windows.Controls.TextBox>().Single(c => System.Windows.Automation.AutomationProperties.GetName(c).StartsWith("分钟数")); var time = controls.OfType<System.Windows.Controls.TextBox>().Single(c => System.Windows.Automation.AutomationProperties.GetName(c) == "时间"); Check(((FrameworkElement)time.Parent).Visibility == Visibility.Collapsed && ((FrameworkElement)relativeMinutes.Parent).Visibility == Visibility.Visible, "relative reminder uses independent minute input");
            combos[1].SelectedIndex = 5; Layout(reminder, 464, 370, "reminder-interval"); var visibleTextFields = controls.OfType<System.Windows.Controls.TextBox>().Where(c => ((FrameworkElement)c.Parent).Visibility == Visibility.Visible).ToArray(); Check(visibleTextFields.Contains(relativeMinutes), "minute field remains present for interval recurrence");
            var day = controls.OfType<System.Windows.Controls.TextBox>().Single(c => System.Windows.Automation.AutomationProperties.GetName(c).StartsWith("日（")); var interval = controls.OfType<System.Windows.Controls.TextBox>().Single(c => System.Windows.Automation.AutomationProperties.GetName(c).StartsWith("间隔数量")); Check(((FrameworkElement)day.Parent).Visibility == Visibility.Collapsed && ((FrameworkElement)interval.Parent).Visibility == Visibility.Visible, "recurrence only displays relevant parameters");
            var reminderButtons = controls.OfType<System.Windows.Controls.Button>().ToArray(); var cancel = reminderButtons.Single(c => c.Content?.ToString() == "取消"); Check(cancel.IsCancel && reminderButtons.Single(c => c.Content?.ToString() == "确定").IsDefault && cancel.TranslatePoint(new Point(), (UIElement)reminder.Content).Y + cancel.ActualHeight <= 370, "reminder buttons stay reachable in short window");
            var scheduled = host.Library.Create(); var simpleReminder = new ScheduleWindow(host, scheduled, true, false); var simpleControls = Descendants((DependencyObject)simpleReminder.Content).ToArray(); simpleControls.OfType<System.Windows.Controls.ComboBox>().Single().SelectedIndex = 1;
            simpleControls.OfType<System.Windows.Controls.TextBox>().Single(c => System.Windows.Automation.AutomationProperties.GetName(c).StartsWith("分钟数")).Text = "15";
            var before = DateTime.UtcNow; simpleControls.OfType<System.Windows.Controls.Button>().Single(c => c.Content?.ToString() == "确定").RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Button.ClickEvent)); Check(scheduled.State == NoteState.Sleeping && scheduled.WakeUtc >= before.AddMinutes(15) && scheduled.WakeUtc <= DateTime.UtcNow.AddMinutes(15), "relative reminder commits correct future wake time");
            var clearSleep = new ScheduleWindow(host, scheduled, true, false); Descendants((DependencyObject)clearSleep.Content).OfType<System.Windows.Controls.Button>().Single(c => c.Content?.ToString() == "清除").RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Button.ClickEvent)); Check(scheduled.State == NoteState.Desktop && scheduled.WakeUtc == null, "clearing sleep restores desktop state");
            var untouched = new ScheduleWindow(host, scheduled, true, false); var untouchedControls = Descendants((DependencyObject)untouched.Content).ToArray();
            Check(!untouchedControls.OfType<System.Windows.Controls.TextBlock>().Any(t => t.Text == Ui.Text("现有提醒")) && !untouchedControls.OfType<System.Windows.Controls.Button>().Any(b => b.Content?.ToString() == Ui.Text("清除")), "empty sleep reminder hides the current-reminder section");
            untouchedControls.OfType<System.Windows.Controls.Button>().Single(c => c.Content?.ToString() == "取消").RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Button.ClickEvent)); Check(scheduled.State == NoteState.Desktop && scheduled.WakeUtc == null, "cancel reminder leaves note unchanged");
            var emptyAlarm = new ScheduleWindow(host, scheduled, false, false); Check(!Descendants((DependencyObject)emptyAlarm.Content).OfType<System.Windows.Controls.Button>().Any(b => b.Content?.ToString() == Ui.Text("清除")), "empty alarm hides the clear action"); emptyAlarm.Close();
            scheduled.AlarmUtc = DateTime.UtcNow.AddHours(1); var existingAlarm = new ScheduleWindow(host, scheduled, false, false); Descendants((DependencyObject)existingAlarm.Content).OfType<System.Windows.Controls.Button>().Single(b => b.Content?.ToString() == Ui.Text("清除")).RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Button.ClickEvent)); Check(scheduled.AlarmUtc == null, "existing alarm retains its clear action");
            var transferFile = host.Library.Catalog.Settings.TransferFile; host.Library.Catalog.Settings.TransferFile = ""; var configuration = new SettingsWindow(host); host.Library.Catalog.Settings.TransferFile = transferFile;
            Check(configuration.ShowInTaskbar, "settings window is independent and visible in the taskbar");
            var navigation = Descendants((DependencyObject)configuration.Content).OfType<System.Windows.Controls.ListBox>().Single();
            Check(navigation.Items.Count == 9, "settings uses a nine-category navigation rail");
            var navigationTemplate = navigation.ItemContainerStyle.Setters.OfType<System.Windows.Setter>().Where(s => s.Property == System.Windows.Controls.Control.TemplateProperty).Select(s => s.Value).OfType<System.Windows.Controls.ControlTemplate>().Single();
            Check(navigationTemplate.Triggers.OfType<System.Windows.Trigger>().Any(t => t.Property == UIElement.IsKeyboardFocusedProperty), "settings navigation has a visible keyboard-focus trigger");
            Layout(configuration, 900, 640, "settings-application-labels");
            var backupLabel = Descendants((DependencyObject)configuration.Content).OfType<System.Windows.Controls.TextBlock>().Single(t => t.Text == Ui.Text("自动备份间隔（小时，0=关闭）"));
            Check(backupLabel.ActualHeight <= 22, "settings labels avoid orphaned wrapped characters at the default width");
            var retentionBox = Descendants((DependencyObject)configuration.Content).OfType<System.Windows.Controls.TextBox>().Single(c => System.Windows.Automation.AutomationProperties.GetName(c) == Ui.Text("自动备份保留上限（天）"));
            Check(retentionBox.Text == "100", "settings exposes default automatic backup retention of 100 days");
            retentionBox.Text = "30";
            Check(Field<Settings>(configuration, "settings").BackupRetentionDays == 30, "settings application page edits backup retention days");
            retentionBox.Text = "-1";
            Check(System.Windows.Automation.AutomationProperties.GetHelpText(retentionBox).Length > 0 && Field<Settings>(configuration, "settings").BackupRetentionDays == 30, "settings rejects negative backup retention days");
            retentionBox.Text = "100";
            for (int i = 0; i < navigation.Items.Count; i++) { navigation.SelectedIndex = i; Layout(configuration, 900, 640, "settings-" + i); }
            navigation.SelectedIndex = 2; var appearanceDraft = Field<Settings>(configuration, "settings"); Layout(configuration, 900, 640, "settings-appearance-default-font");
            var defaultFontBox = Descendants((DependencyObject)configuration.Content).OfType<System.Windows.Controls.ComboBox>().Single(c => System.Windows.Automation.AutomationProperties.GetName(c) == Ui.Text("默认字体"));
            defaultFontBox.ApplyTemplate(); Check(defaultFontBox.Template.FindName("PART_Popup", defaultFontBox) is System.Windows.Controls.Primitives.Popup, "settings dropdowns use the flat themed template");
            var defaultSizeBox = Descendants((DependencyObject)configuration.Content).OfType<System.Windows.Controls.TextBox>().Single(c => System.Windows.Automation.AutomationProperties.GetName(c) == Ui.Text("默认字号（px）"));
            Check(defaultSizeBox.Text == "12", "settings appearance shows 12px as the default new-note font size");
            var scrollDefaultToggle = Descendants((DependencyObject)configuration.Content).OfType<System.Windows.Controls.Primitives.ToggleButton>().Single(t => System.Windows.Automation.AutomationProperties.GetName(t) == Ui.Text("打开便签时默认开启滚动模式"));
            Check(scrollDefaultToggle.IsChecked == true && appearanceDraft.DefaultScrollbar, "settings appearance scroll mode default is checked");
            scrollDefaultToggle.IsChecked = false; Check(!appearanceDraft.DefaultScrollbar, "settings appearance edits default scroll mode"); scrollDefaultToggle.IsChecked = true;
            defaultFontBox.SelectedItem = defaultFontBox.Items.Cast<object>().First(item => item.ToString().Contains("Consolas")); defaultSizeBox.Text = "16";
            Check(appearanceDraft.DefaultFontName == "Consolas" && appearanceDraft.DefaultFontSize == 16, "settings appearance page edits default note font and integer pixel size");
            defaultSizeBox.Text = "10.5"; Check(System.Windows.Automation.AutomationProperties.GetHelpText(defaultSizeBox).Length > 0 && appearanceDraft.DefaultFontSize == 16, "default note font size rejects decimal input"); defaultSizeBox.Text = "10";
            navigation.SelectedIndex = 3; var zoomDraft = Field<Settings>(configuration, "settings");
            var zoomMinBox = Descendants((DependencyObject)configuration.Content).OfType<System.Windows.Controls.TextBox>().Single(c => System.Windows.Automation.AutomationProperties.GetName(c) == Ui.Text("最小字号（px）"));
            var zoomMaxBox = Descendants((DependencyObject)configuration.Content).OfType<System.Windows.Controls.TextBox>().Single(c => System.Windows.Automation.AutomationProperties.GetName(c) == Ui.Text("最大字号（px）"));
            zoomMinBox.Text = "10"; zoomMaxBox.Text = "80";
            Check(zoomDraft.ZoomMinFontSize == 10 && zoomDraft.ZoomMaxFontSize == 80, "settings content page edits integer zoom font limits");
            zoomMinBox.Text = "9.5"; Check(System.Windows.Automation.AutomationProperties.GetHelpText(zoomMinBox).Length > 0 && zoomDraft.ZoomMinFontSize == 10, "zoom font limit rejects decimal input"); zoomMinBox.Text = "9";
            zoomMinBox.Text = "1"; zoomMaxBox.Text = "200"; Check(zoomDraft.ZoomMinFontSize == 1 && zoomDraft.ZoomMaxFontSize == 200, "settings content page accepts one and 200 pixel limits");
            zoomMinBox.Text = "0"; Check(System.Windows.Automation.AutomationProperties.GetHelpText(zoomMinBox).Length > 0, "zoom font limit rejects values below one pixel"); zoomMinBox.Text = "1";
            zoomMaxBox.Text = "201"; Check(System.Windows.Automation.AutomationProperties.GetHelpText(zoomMaxBox).Length > 0, "zoom font limit rejects values above 200 pixels"); zoomMaxBox.Text = "200";
            zoomMinBox.Text = "9"; zoomMaxBox.Text = "80";
            zoomMinBox.Text = "invalid"; Check(System.Windows.Automation.AutomationProperties.GetHelpText(zoomMinBox).Length > 0, "zoom font limit rejects non-numeric input"); zoomMinBox.Text = "9";
            var addProtocol = Descendants((DependencyObject)configuration.Content).OfType<System.Windows.Controls.Button>().Single(c => c.Content?.ToString() == Ui.Text("新增协议"));
            addProtocol.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Button.ClickEvent));
            addProtocol = Descendants((DependencyObject)configuration.Content).OfType<System.Windows.Controls.Button>().Single(c => c.Content?.ToString() == Ui.Text("新增协议"));
            addProtocol.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Button.ClickEvent));
            Func<System.Windows.Controls.TextBox[]> protocolBoxesNow = () => Descendants((DependencyObject)configuration.Content).OfType<System.Windows.Controls.TextBox>().Where(c => (System.Windows.Automation.AutomationProperties.GetName(c) ?? "").StartsWith(Ui.Text("链接协议") + " ")).OrderBy(c => System.Windows.Automation.AutomationProperties.GetName(c)).ToArray();
            var protocolBoxes = protocolBoxesNow();
            Check(protocolBoxes.Length == 2 && System.Windows.Automation.AutomationProperties.GetName(protocolBoxes[0]) == Ui.Text("链接协议") + " 1", "settings link protocol list adds editable rows");
            protocolBoxes[0].Text = "aki-ue-workbench";
            protocolBoxes[1].Text = "custom.app";
            Check(zoomDraft.CustomLinkSchemes.SequenceEqual(new[] { "aki-ue-workbench", "custom.app" }), "settings link protocol list edits entries");
            protocolBoxes[1].Text = "bad scheme!";
            Check(System.Windows.Automation.AutomationProperties.GetHelpText(protocolBoxes[1]).Length > 0 && zoomDraft.CustomLinkSchemes.SequenceEqual(new[] { "aki-ue-workbench" }), "settings link protocol list rejects invalid entry");
            protocolBoxes[1].Text = "AKI-UE-Workbench";
            Check(System.Windows.Automation.AutomationProperties.GetHelpText(protocolBoxes[0]).Length > 0 && System.Windows.Automation.AutomationProperties.GetHelpText(protocolBoxes[1]).Length > 0, "settings link protocol list rejects duplicate entry");
            protocolBoxes[1].Text = "custom.app";
            var protocolDelete = Descendants((DependencyObject)configuration.Content).OfType<System.Windows.Controls.Button>().Where(c => c.Content?.ToString() == Ui.Text("删除")).ToArray();
            Check(protocolDelete.Length == 2, "settings link protocol list exposes per-row delete buttons");
            protocolDelete[1].RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Button.ClickEvent));
            protocolBoxes = protocolBoxesNow();
            Check(protocolBoxes.Length == 1 && protocolBoxes[0].Text == "aki-ue-workbench" && zoomDraft.CustomLinkSchemes.SequenceEqual(new[] { "aki-ue-workbench" }), "settings link protocol list deletes entries");
            Check(Descendants((DependencyObject)configuration.Content).OfType<System.Windows.Controls.Button>().Single(c => c.Content?.ToString() == "取消").IsCancel, "settings supports Escape cancel");
            Layout(configuration, 900, 640, "settings-content-scrollbars"); UiTheme.ApplyThinScrollBars(configuration); configuration.UpdateLayout(); var settingsBars = VisualDescendants((DependencyObject)configuration.Content).OfType<System.Windows.Controls.Primitives.ScrollBar>().ToArray();
            Check(settingsBars.Any(b => b.Visibility == Visibility.Visible) && settingsBars.Where(b => b.Visibility == Visibility.Visible).All(b => b.Orientation == System.Windows.Controls.Orientation.Vertical ? Math.Abs(b.ActualWidth - 6) < .1 : Math.Abs(b.ActualHeight - 6) < .1), "settings dialog scrollbars render at 6px");
            navigation.SelectedIndex = 8; Layout(configuration, 900, 640, "settings-data");
            var dataButtons = Descendants((DependencyObject)configuration.Content).OfType<System.Windows.Controls.Button>().Select(c => c.Content?.ToString()).ToArray();
            Check(dataButtons.Contains("备份…") && dataButtons.Contains("恢复全部…") && dataButtons.Contains("导入便签…") && dataButtons.Contains("救回屏幕外便签"), "settings data page owns import and recovery actions");
            navigation.SelectedIndex = 1;
            var settingsDraft = Field<Settings>(configuration, "settings");
            var startToggle = Descendants((DependencyObject)configuration.Content).OfType<System.Windows.Controls.Primitives.ToggleButton>().Single(t => System.Windows.Automation.AutomationProperties.GetName(t) == Ui.Text("启动时隐藏全部便签"));
            Check(startToggle.Template.Triggers.OfType<System.Windows.Trigger>().Any(t => t.Property == UIElement.IsKeyboardFocusedProperty), "settings switches have a visible keyboard-focus trigger");
            var startRow = (System.Windows.Controls.DockPanel)startToggle.Parent; bool startHidden = settingsDraft.StartHidden;
            startRow.RaiseEvent(new System.Windows.Input.MouseButtonEventArgs(System.Windows.Input.Mouse.PrimaryDevice, 0, System.Windows.Input.MouseButton.Left) { RoutedEvent = UIElement.MouseLeftButtonUpEvent });
            Check(settingsDraft.StartHidden != startHidden && startToggle.IsChecked == settingsDraft.StartHidden, "clicking a switch label or row toggles the setting once");
            startToggle.IsEnabled = false; startHidden = settingsDraft.StartHidden;
            startRow.RaiseEvent(new System.Windows.Input.MouseButtonEventArgs(System.Windows.Input.Mouse.PrimaryDevice, 0, System.Windows.Input.MouseButton.Left) { RoutedEvent = UIElement.MouseLeftButtonUpEvent });
            Check(settingsDraft.StartHidden == startHidden, "disabled switch rows do not respond to clicks"); startToggle.IsEnabled = true;
            var snapBox = Descendants((DependencyObject)configuration.Content).OfType<System.Windows.Controls.TextBox>().Single(c => System.Windows.Automation.AutomationProperties.GetName(c) == "吸附距离");
            snapBox.Text = "invalid";
            navigation.SelectedIndex = 8; navigation.SelectedIndex = 1;
            snapBox = Descendants((DependencyObject)configuration.Content).OfType<System.Windows.Controls.TextBox>().Single(c => System.Windows.Automation.AutomationProperties.GetName(c) == "吸附距离");
            Check(snapBox.Text == "invalid" && System.Windows.Automation.AutomationProperties.GetHelpText(snapBox).Length > 0, "invalid numeric draft remains visible after switching pages");
            navigation.SelectedIndex = 8;
            Descendants((DependencyObject)configuration.Content).OfType<System.Windows.Controls.Button>().Single(c => c.Content?.ToString() == "保存").RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Button.ClickEvent));
            Check(navigation.SelectedIndex == 1, "save navigates to a field error on another page");
            snapBox = Descendants((DependencyObject)configuration.Content).OfType<System.Windows.Controls.TextBox>().Single(c => System.Windows.Automation.AutomationProperties.GetName(c) == "吸附距离"); snapBox.Text = "12";
            Check(System.Windows.Automation.AutomationProperties.GetHelpText(snapBox).Length == 0, "correcting invalid numeric draft clears field feedback");
            navigation.SelectedIndex = 5;
            var portBox = Descendants((DependencyObject)configuration.Content).OfType<System.Windows.Controls.TextBox>().Single(c => c.Tag != null && c.Tag.GetType().GetField("Key", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)?.GetValue(c.Tag).ToString() == "NetworkPort");
            portBox.Text = "abc"; navigation.SelectedIndex = 0;
            var previewLanguage = Descendants((DependencyObject)configuration.Content).OfType<System.Windows.Controls.ComboBox>().Single(c => System.Windows.Automation.AutomationProperties.GetName(c) == "界面语言"); previewLanguage.SelectedIndex = 1;
            navigation = Descendants((DependencyObject)configuration.Content).OfType<System.Windows.Controls.ListBox>().Single(); navigation.SelectedIndex = 5;
            portBox = Descendants((DependencyObject)configuration.Content).OfType<System.Windows.Controls.TextBox>().Single(c => System.Windows.Automation.AutomationProperties.GetName(c) == "Listen port");
            Check(portBox.Text == "abc" && System.Windows.Automation.AutomationProperties.GetHelpText(portBox).Length > 0, "invalid port survives page and language changes"); portBox.Text = "52673";
            navigation.SelectedIndex = 3; Layout(configuration, 900, 640, "settings-content-en");
            navigation.SelectedIndex = 0; previewLanguage = Descendants((DependencyObject)configuration.Content).OfType<System.Windows.Controls.ComboBox>().Single(c => System.Windows.Automation.AutomationProperties.GetName(c) == "Language"); previewLanguage.SelectedIndex = 0;
            navigation = Descendants((DependencyObject)configuration.Content).OfType<System.Windows.Controls.ListBox>().Single(); navigation.SelectedIndex = 2;
            var styleSelector = Descendants((DependencyObject)configuration.Content).OfType<System.Windows.Controls.ComboBox>().Single(c => System.Windows.Automation.AutomationProperties.GetName(c) == "样式");
            var tabWidthBox = Descendants((DependencyObject)configuration.Content).OfType<System.Windows.Controls.TextBox>().Single(c => System.Windows.Automation.AutomationProperties.GetName(c) == "Tab 宽度（twips）"); tabWidthBox.Text = "bad";
            styleSelector.SelectedIndex = 1;
            Descendants((DependencyObject)configuration.Content).OfType<System.Windows.Controls.Button>().Single(c => c.Content?.ToString() == "保存").RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Button.ClickEvent));
            styleSelector = Descendants((DependencyObject)configuration.Content).OfType<System.Windows.Controls.ComboBox>().Single(c => System.Windows.Automation.AutomationProperties.GetName(c) == "样式");
            tabWidthBox = Descendants((DependencyObject)configuration.Content).OfType<System.Windows.Controls.TextBox>().Single(c => System.Windows.Automation.AutomationProperties.GetName(c) == "Tab 宽度（twips）");
            Check(styleSelector.SelectedIndex == 0 && tabWidthBox.Text == "bad", "save locates an invalid field in another style"); tabWidthBox.Text = "720";
            var styleName = Descendants((DependencyObject)configuration.Content).OfType<System.Windows.Controls.TextBox>().Single(c => System.Windows.Automation.AutomationProperties.GetName(c) == "名称"); styleName.Text = "Renamed style";
            Check(styleSelector.SelectedIndex == 0 && styleSelector.Items[0].ToString().Contains("Renamed style"), "style name refreshes without changing selection");
            navigation.SelectedIndex = 7;
            var hotkeyTabs = Descendants((DependencyObject)configuration.Content).OfType<System.Windows.Controls.TabControl>().Single();
            Check(hotkeyTabs.Items.Count == 2 && hotkeyTabs.ItemContainerStyle != null, "settings separates global and in-app shortcuts with themed tabs");
            Check(Descendants((DependencyObject)configuration.Content).OfType<System.Windows.Controls.Button>().Any(b => b.Content?.ToString() == Ui.Text("恢复默认设置")), "settings footer exposes restore defaults");
            var modifierChecks = Descendants((DependencyObject)configuration.Content).OfType<System.Windows.Controls.CheckBox>().Where(c => c.Content?.ToString() == "Ctrl").ToArray();
            Check(modifierChecks.Length > 0 && modifierChecks.All(c => c.Style != null), "settings modifier checkboxes use the themed style");
            hotkeyTabs.SelectedIndex = 0; Layout(configuration, 900, 640, "settings-hotkeys-global");
            Check(Descendants((DependencyObject)configuration.Content).OfType<System.Windows.Controls.Primitives.ToggleButton>().Any(c => object.Equals(c.Tag, "global-manage")), "global manage shortcut can be configured");
            hotkeyTabs.SelectedIndex = 1; Layout(configuration, 900, 640, "settings-hotkeys-app");
            var shortcutSearchBox = Descendants((DependencyObject)configuration.Content).OfType<System.Windows.Controls.TextBox>().Single(t => System.Windows.Automation.AutomationProperties.GetName(t) == Ui.Text("搜索快捷键名称或按键"));
            var shortcutSearchLabel = Descendants((DependencyObject)configuration.Content).OfType<System.Windows.Controls.TextBlock>().Single(t => t.Text == Ui.Text("搜索快捷键名称或按键"));
            Check(shortcutSearchLabel.TranslatePoint(new Point(0, shortcutSearchLabel.ActualHeight), (UIElement)configuration.Content).Y <= shortcutSearchBox.TranslatePoint(new Point(), (UIElement)configuration.Content).Y + .5, "shortcut search has a persistent label above the input");
            var draft = Field<Settings>(configuration, "settings");
            var newToggle = Descendants((DependencyObject)configuration.Content).OfType<System.Windows.Controls.Primitives.ToggleButton>().FirstOrDefault(c => object.Equals(c.Tag, "new"));
            var newKey = Descendants((DependencyObject)configuration.Content).OfType<System.Windows.Controls.TextBox>().FirstOrDefault(c => object.Equals(c.Tag, "new"));
            Check(newToggle != null && newToggle.IsChecked == true && newKey != null && newKey.Text == "N", "in-app shortcut row exposes toggle and captured key");
            newToggle.IsChecked = false;
            Check(draft.Shortcuts["new"] == "" && draft.DisabledShortcuts.ContainsKey("new"), "disabling in-app shortcut preserves its gesture");
            using (var keySource = new HwndSource(new HwndSourceParameters("disabled-key-capture-test")))
            {
                newKey.RaiseEvent(new System.Windows.Input.KeyEventArgs(System.Windows.Input.Keyboard.PrimaryDevice, keySource, 0, System.Windows.Input.Key.Q) { RoutedEvent = System.Windows.Input.Keyboard.PreviewKeyDownEvent });
            }
            Check(newToggle.IsChecked == false && draft.Shortcuts["new"] == "" && draft.DisabledShortcuts["new"].EndsWith("Q"), "editing disabled shortcut does not enable it");
            newToggle.IsChecked = true;
            Check(draft.Shortcuts["new"].EndsWith("Q") && !draft.DisabledShortcuts.ContainsKey("new"), "enabling in-app shortcut restores edited gesture");
            using (var source = new System.Windows.Interop.HwndSource(new System.Windows.Interop.HwndSourceParameters("key-capture-test")))
            {
                newKey.RaiseEvent(new System.Windows.Input.KeyEventArgs(System.Windows.Input.Keyboard.PrimaryDevice, source, 0, System.Windows.Input.Key.Q) { RoutedEvent = System.Windows.Input.Keyboard.PreviewKeyDownEvent });
            }
            Check(newKey.Text == "Q" && draft.Shortcuts["new"] == "Q", "hotkey key input captures a new key");
            navigation.SelectedIndex = 0;
            var language = Descendants((DependencyObject)configuration.Content).OfType<System.Windows.Controls.ComboBox>().Single(c => System.Windows.Automation.AutomationProperties.GetName(c) == "界面语言");
            language.SelectedIndex = 1;
            Check(Ui.Text("保存") == "Save" && configuration.Title == "DeskPins Settings", "language dropdown previews English");
            var auditedTranslations = new System.Collections.Generic.Dictionary<string, string> { { "未知", "Unknown" }, { "备份已损坏。", "The backup is corrupted." }, { "新堆叠", "New stack" }, { "DeskPins 图片便签", "DeskPins image note" }, { "语言", "Language" }, { "显示 / 隐藏便签", "Show / hide notes" }, { "加密", "Encrypted" }, { "状态", "Status" }, { "日", "Day" }, { "月", "Month" }, { "吸附距离", "Snap distance" }, { "吸附间隙", "Snap gap" }, { "图片撤销层数", "Image undo levels" }, { "API 响应超时。", "API response timed out." } };
            Check(auditedTranslations.All(pair => Ui.Text(pair.Key) == pair.Value), "audited Chinese interface strings have exact English translations");
            Layout(configuration, 900, 640, "settings-en");
            navigation = Descendants((DependencyObject)configuration.Content).OfType<System.Windows.Controls.ListBox>().Single(); navigation.SelectedIndex = 7;
            hotkeyTabs = Descendants((DependencyObject)configuration.Content).OfType<System.Windows.Controls.TabControl>().Single();
            hotkeyTabs.SelectedIndex = 1; Layout(configuration, 900, 640, "settings-hotkeys-en");
            Check(((System.Windows.Controls.TabItem)hotkeyTabs.Items[0]).Header.ToString() == "Global shortcuts", "hotkey tabs follow the selected language");
            navigation.SelectedIndex = 0;
            language = Descendants((DependencyObject)configuration.Content).OfType<System.Windows.Controls.ComboBox>().Single(c => System.Windows.Automation.AutomationProperties.GetName(c) == "Language");
            language.SelectedIndex = 0;
            Check(Ui.Text("保存") == "保存", "language dropdown returns to Chinese");
            Descendants((DependencyObject)configuration.Content).OfType<System.Windows.Controls.Button>().Single(c => c.Content?.ToString() == "保存").RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Button.ClickEvent));
            Check(host.Library.Catalog.Settings.Language == "zh-CN", "settings save commits the selected language");
            Check(host.Library.Catalog.Settings.CustomLinkSchemes.SequenceEqual(new[] { "aki-ue-workbench" }), "settings save commits custom link protocols");
            var savedName = host.Library.Catalog.Settings.Styles[0].Name; Field<Settings>(configuration, "settings").Styles[0].Name = "Unsaved mutation";
            Check(host.Library.Catalog.Settings.Styles[0].Name == savedName, "committed settings do not share the mutable editor draft");
            var reloadConfiguration = new SettingsWindow(host); var reloadDraft = Field<Settings>(reloadConfiguration, "settings"); reloadDraft.NetworkPort = 123;
            typeof(SettingsWindow).GetMethod("ReloadDraft", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance).Invoke(reloadConfiguration, null);
            Check(!ReferenceEquals(reloadDraft, Field<Settings>(reloadConfiguration, "settings")) && Field<Settings>(reloadConfiguration, "settings").NetworkPort == host.Library.Catalog.Settings.NetworkPort, "restore reload discards old settings draft");             var restoredLanguage = host.Library.Catalog.Settings.Language; host.Library.Catalog.Settings.Language = Path.Combine(Path.GetDirectoryName(host.Library.Repository.FilePath), "missing-language.json");
            typeof(SettingsWindow).GetMethod("ReloadDraft", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance).Invoke(reloadConfiguration, null);
            Check(Descendants((DependencyObject)reloadConfiguration.Content).OfType<System.Windows.Controls.ListBox>().Single().Items.Count == 9 && Field<string>(reloadConfiguration, "statusMessage").Contains("missing-language"), "restore rebuilds controls even when the saved language cannot load");
            host.Library.Catalog.Settings.Language = restoredLanguage; Ui.LoadLanguage(restoredLanguage); reloadConfiguration.Close();
            foreach (var kind in new[] { "folders", "tags" }) { var collection = new CollectionsWindow(host, kind); Layout(collection, 444, 280, "collection-" + kind); Check(Descendants((DependencyObject)collection.Content).OfType<System.Windows.Controls.Button>().Single(c => c.Content?.ToString() == "关闭").IsCancel, "collection keyboard close " + kind); collection.Close(); }
            var attachmentCandidates = new[] { new WindowInfo { Handle = (IntPtr)101, Title = "Sample document — Editor", Class = "SampleEditor" }, new WindowInfo { Handle = (IntPtr)102, Title = "Browser", Class = "Chrome_WidgetWin" } };
            var attachment = new AttachWindow(host, note, attachmentCandidates);
            var attachmentList = Descendants((DependencyObject)attachment.Content).OfType<System.Windows.Controls.ListBox>().Single();
            Check(attachmentList.Items.Count == 2, "attachment dialog lists candidate windows");
            var attachSearch = Descendants((DependencyObject)attachment.Content).OfType<System.Windows.Controls.TextBox>().Single(t => System.Windows.Automation.AutomationProperties.GetName(t) == Ui.Text("搜索窗口"));
            attachSearch.Text = "editor";
            Check(attachmentList.Items.Count == 1 && ((WindowInfo)attachmentList.Items[0]).Title == "Sample document — Editor", "attachment search filters windows by title");
            attachSearch.Text = "Chrome";
            Check(attachmentList.Items.Count == 1 && ((WindowInfo)attachmentList.Items[0]).Title == "Browser", "attachment search filters windows by class");
            attachSearch.Text = "missing";
            Check(attachmentList.Items.Count == 0, "attachment search yields an empty list without matches");
            attachSearch.Text = "";
            Check(attachmentList.Items.Count == 2, "clearing attachment search restores candidate windows");
            Layout(attachment, 524, 360, "attachment"); Check(Descendants((DependencyObject)attachment.Content).OfType<System.Windows.Controls.Button>().Single(c => c.Content?.ToString() == "确定").IsDefault, "attachment supports Enter confirm");
            var calendarHost = Field<System.Windows.Controls.Border>(manager, "calendarHost"); for (int category = 0; category <= 10; category++) { SelectCategory(categories, category); Layout(manager, 900, 520, "manager-category-" + category); Check(category == 0 ? homeView.ActualWidth >= 500 : notes.ActualWidth >= 200 && preview.ActualWidth >= 200, "minimum manager layout in category " + category); if (category == 1) { UiTheme.ApplyThinScrollBars(manager); manager.UpdateLayout(); var bar = VisualDescendants((DependencyObject)notes).OfType<System.Windows.Controls.Primitives.ScrollBar>().FirstOrDefault(b => b.Orientation == System.Windows.Controls.Orientation.Vertical); Check(bar != null && Math.Abs(bar.ActualWidth - 6) < .1, "manager list scrollbar renders at 6px"); } if (category == 6) { Check(notes.ActualHeight >= 120, "calendar keeps a usable note list at minimum size"); Check(calendarHost.ActualHeight <= 240, "compact calendar leaves room for the note list"); var lastDay = Descendants(calendarHost).OfType<System.Windows.Controls.Button>().Where(b => b.Tag is DateTime).OrderBy(b => (DateTime)b.Tag).Last(); Check(lastDay.TranslatePoint(new Point(0, lastDay.ActualHeight), calendarHost).Y <= calendarHost.ActualHeight + .5, "calendar shows the complete month without clipping"); } }
            var noteWindow = host.Windows.Values.First(w => w.TextEditor != null); noteWindow.Note.Scrollbar = true; noteWindow.ApplyModel(); new System.Windows.Documents.TextRange(noteWindow.TextEditor.Document.ContentStart, noteWindow.TextEditor.Document.ContentEnd).Text = string.Join("\n", Enumerable.Repeat("Scrollable note text", 40)); Layout(noteWindow, 180, 120, "note-text"); Check(noteWindow.TextEditor.ActualHeight > 50, "text note keeps editable body below title"); UiTheme.ApplyThinScrollBars(noteWindow); noteWindow.UpdateLayout(); var textBar = VisualDescendants((DependencyObject)noteWindow.Content).OfType<System.Windows.Controls.Primitives.ScrollBar>().FirstOrDefault(b => b.Orientation == System.Windows.Controls.Orientation.Vertical); Check(textBar != null && Math.Abs(textBar.ActualWidth - 6) < .1, "text note scrollbar renders at 6px"); noteWindow.ToggleRoll(); Layout(noteWindow, 260, 24, "note-rolled"); noteWindow.ToggleRoll();
            var imageWindow = host.Windows.Values.First(w => w.ImageEditor != null); Layout(imageWindow, 260, 190, "note-image"); Check(imageWindow.ImageEditor.ActualWidth >= 250, "image note keeps canvas scrollable"); imageWindow.ImageEditor.Width = 500; imageWindow.ImageEditor.Height = 400; Layout(imageWindow, 140, 100, "note-image-scrollbars"); UiTheme.ApplyThinScrollBars(imageWindow); imageWindow.UpdateLayout(); var imageBars = VisualDescendants((DependencyObject)imageWindow.Content).OfType<System.Windows.Controls.Primitives.ScrollBar>().Where(b => b.Visibility == Visibility.Visible).ToArray(); Check(imageBars.Any(b => b.Orientation == System.Windows.Controls.Orientation.Vertical && Math.Abs(b.ActualWidth - 6) < .1) && imageBars.Any(b => b.Orientation == System.Windows.Controls.Orientation.Horizontal && Math.Abs(b.ActualHeight - 6) < .1), "image note scrollbars render at 6px");
            var dockCatalog = host.Library.Catalog;
            var dockStackA = new NoteStack { Name = "Sample stack with a long title that must be trimmed" }; var dockStackB = new NoteStack { Name = "Second stack" };
            dockCatalog.Stacks.Add(dockStackA); dockCatalog.Stacks.Add(dockStackB); dockCatalog.Normalize();
            Check(dockStackA.Color != dockStackB.Color && NoteStack.Palette.Contains(dockStackA.Color) && NoteStack.Palette.Contains(dockStackB.Color), "stacks auto-assign distinct palette colors");
            dockCatalog.StackDockWidth = 200; dockCatalog.StackDockTopmost = true;
            var dock = new StackDockWindow(host); dock.Refresh();
            Check(dock.Topmost && dock.Height < 40, "stack dock restores topmost state as a compact horizontal bar");
            Check(Math.Abs(dock.Width - 200) > .1, "stack dock fits its horizontal tabs instead of the old saved width");
            var dockTabs = Field<System.Windows.Controls.StackPanel>(dock, "tabs");
            Check(dockTabs.Orientation == System.Windows.Controls.Orientation.Horizontal && dockTabs.Children.Count == dockCatalog.Stacks.Count, "stack dock lists every stack as one horizontal tab");
            Func<System.Windows.Controls.Border> tabA = () => dockTabs.Children.OfType<System.Windows.Controls.Border>().First(r => Descendants(r).OfType<System.Windows.Controls.TextBlock>().Any(t => t.Text == dockStackA.Name));
            var firstTabTexts = Descendants(tabA()).OfType<System.Windows.Controls.TextBlock>().Select(t => t.Text).ToArray();
            Check(firstTabTexts.Contains(dockStackA.Name) && firstTabTexts.Contains("0"), "stack tab shows the name and note count");
            var stableTab = tabA();
            dock.Refresh();
            Check(ReferenceEquals(stableTab, tabA()), "stack dock refresh preserves tab instances when data is unchanged");
            Func<System.Windows.Controls.Border> tabB = () => dockTabs.Children.OfType<System.Windows.Controls.Border>().First(r => Descendants(r).OfType<System.Windows.Controls.TextBlock>().Any(t => t.Text == dockStackB.Name));
            var dockRoot = Field<System.Windows.Controls.Border>(dock, "root");
            Check(SystemParameters.HighContrast || dockRoot.Background == Ui.Brush(UiTheme.DarkBarBackground), "stack dock uses a dark bar background");
            Check(dockRoot.CornerRadius.TopLeft > 0 && dockRoot.CornerRadius.BottomRight > 0, "stack dock uses rounded outer corners");
            Check(dockRoot.BorderThickness.Top == 0 && dockRoot.BorderThickness.Bottom == 0 && dockRoot.BorderThickness.Left > 0 && dockRoot.BorderThickness.Right > 0, "stack dock removes top and bottom borders but keeps the sides");
            Check(tabA().Margin.Top == 0 && tabA().Margin.Bottom == 0, "stack tabs touch the top and bottom edges");
            Check(SystemParameters.HighContrast || Descendants(tabA()).OfType<System.Windows.Controls.TextBlock>().First(t => t.Text == dockStackA.Name).Foreground == Ui.Brush(UiTheme.DarkText), "stack tab uses light text on the dark bar");
            Check(SystemParameters.HighContrast || dock.ContextMenu.Background == Ui.Brush(UiTheme.DarkMenuBackground), "stack dock context menu follows the dark theme");
            tabB().RaiseEvent(new System.Windows.Input.MouseEventArgs(System.Windows.Input.Mouse.PrimaryDevice, 0) { RoutedEvent = UIElement.MouseEnterEvent });
            Check(SystemParameters.HighContrast || tabB().Background == Ui.Brush(UiTheme.DarkBarHover), "stack tab hover uses the dark hover color");
            tabB().RaiseEvent(new System.Windows.Input.MouseEventArgs(System.Windows.Input.Mouse.PrimaryDevice, 0) { RoutedEvent = UIElement.MouseLeaveEvent });
            var normalTabWidth = tabA().DesiredSize.Width;
            var toggleStack = typeof(StackDockWindow).GetMethod("Toggle", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance);
            toggleStack.Invoke(dock, new object[] { dockStackA });
            Check(dockStackA.Expanded, "tab click toggles stack expansion");
            dock.Refresh();
            Check(tabA().Background != System.Windows.Media.Brushes.Transparent, "expanded stack tab is tinted with its group color for a clear state cue");
            Check(Descendants(tabA()).OfType<System.Windows.Controls.TextBlock>().Any(t => t.Text == dockStackA.Name && t.FontWeight == FontWeights.SemiBold), "expanded stack tab bolds its name");
            noteWindow.Note.StackId = dockStackA.Id; noteWindow.RefreshAppearance();
            var noteClose = Field<System.Windows.Controls.Button>(noteWindow, "closeButton");
            Check(noteClose.Background == Ui.Brush(dockStackA.Color) && noteClose.Foreground == Ui.TextOn(dockStackA.Color), "note close button carries its stack group color");
            Check(Field<System.Windows.Controls.TextBlock>(noteWindow, "indicator").Background != Ui.Brush(dockStackA.Color), "note left indicator stays reserved for the pin state");
            noteWindow.Note.Topmost = true; noteWindow.RefreshAppearance();
            Check(Field<System.Windows.Controls.TextBlock>(noteWindow, "indicator").Background == Ui.Brush("#9CC3E5"), "note left indicator shows topmost pin state in light blue");
            var pinBlock = Field<System.Windows.Controls.TextBlock>(noteWindow, "indicator");
            Check(pinBlock.Cursor == System.Windows.Input.Cursors.Hand, "note pin indicator is clickable");
            noteWindow.Note.Topmost = false; noteWindow.RefreshAppearance();
            var idlePinBackground = pinBlock.Background;
            pinBlock.RaiseEvent(new System.Windows.Input.MouseEventArgs(System.Windows.Input.Mouse.PrimaryDevice, 0) { RoutedEvent = UIElement.MouseEnterEvent });
            Check(pinBlock.Background != idlePinBackground, "unpinned note pin indicator previews its action on hover");
            pinBlock.RaiseEvent(new System.Windows.Input.MouseButtonEventArgs(System.Windows.Input.Mouse.PrimaryDevice, 0, System.Windows.Input.MouseButton.Left) { RoutedEvent = UIElement.MouseLeftButtonDownEvent });
            Check(noteWindow.Note.Topmost && pinBlock.Background == Ui.Brush("#9CC3E5"), "clicking the pin indicator pins the note");
            pinBlock.RaiseEvent(new System.Windows.Input.MouseButtonEventArgs(System.Windows.Input.Mouse.PrimaryDevice, 0, System.Windows.Input.MouseButton.Left) { RoutedEvent = UIElement.MouseLeftButtonDownEvent });
            Check(!noteWindow.Note.Topmost, "clicking the pinned indicator unpins the note");
            pinBlock.RaiseEvent(new System.Windows.Input.MouseEventArgs(System.Windows.Input.Mouse.PrimaryDevice, 0) { RoutedEvent = UIElement.MouseLeaveEvent });
            Check(pinBlock.Background == Field<System.Windows.Controls.Border>(noteWindow, "title").Background, "pin indicator returns to the title bar color after hover ends");
            var overPinIndicator = typeof(NoteWindow).GetMethod("OverPinIndicator", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance);
            Check((bool)overPinIndicator.Invoke(noteWindow, new object[] { new Point(3, 10) }) && !(bool)overPinIndicator.Invoke(noteWindow, new object[] { new Point(60, 10) }), "pin block is excluded from the left resize edge");
            noteWindow.Note.Topmost = false; noteWindow.Note.StackId = ""; noteWindow.RefreshAppearance();
            var dockPin = Field<System.Windows.Controls.Border>(dock, "pinIndicator");
            Check(dockPin.Background == Ui.Brush("#9CC3E5"), "stack dock shows pin state as a left color block");
            dockPin.RaiseEvent(new System.Windows.Input.MouseButtonEventArgs(System.Windows.Input.Mouse.PrimaryDevice, 0, System.Windows.Input.MouseButton.Left) { RoutedEvent = UIElement.MouseLeftButtonDownEvent });
            Check(!dock.Topmost && !dockCatalog.StackDockTopmost && dockPin.Background == System.Windows.Media.Brushes.Transparent, "clicking the stack dock pin block toggles panel topmost");
            dockPin.RaiseEvent(new System.Windows.Input.MouseEventArgs(System.Windows.Input.Mouse.PrimaryDevice, 0) { RoutedEvent = UIElement.MouseEnterEvent });
            Check(dockPin.Background == Ui.Brush(UiTheme.PinHoverColor), "unpinned stack dock pin block previews its action on hover");
            dockPin.RaiseEvent(new System.Windows.Input.MouseEventArgs(System.Windows.Input.Mouse.PrimaryDevice, 0) { RoutedEvent = UIElement.MouseLeaveEvent });
            var moveStack = typeof(StackDockWindow).GetMethod("MoveStack", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance);
            moveStack.Invoke(dock, new object[] { dockStackB, dockStackA, false });
            Check(dockCatalog.Stacks.IndexOf(dockStackB) < dockCatalog.Stacks.IndexOf(dockStackA), "stack tabs can be reordered before a target and the order persists");
            moveStack.Invoke(dock, new object[] { dockStackB, dockStackA, true });
            Check(dockCatalog.Stacks.IndexOf(dockStackA) < dockCatalog.Stacks.IndexOf(dockStackB), "stack tabs can be reordered after a target and the order persists");
            dockCatalog.StackDockMinimal = true; dock.Refresh();
            var minimalTab = tabA();
            var minimalTabTexts = Descendants(minimalTab).OfType<System.Windows.Controls.TextBlock>().Where(t => t.Visibility == Visibility.Visible).Select(t => t.Text).ToArray();
            Check(!minimalTabTexts.Contains(dockStackA.Name) && minimalTabTexts.Contains("0"), "minimal stack tab hides the name but keeps the count");
            Check(tabA().DesiredSize.Width < normalTabWidth, "minimal stack tabs are narrower than normal tabs");
            Layout(dock, Math.Max(40, dock.Width), dock.Height, "stack-dock-minimal");
            dockCatalog.StackDockMinimal = false; dock.Refresh();
            dockCatalog.StackDockTopmost = true; dock.Refresh();
            Layout(dock, Math.Max(100, dock.Width), dock.Height, "stack-dock"); dock.Close();
            dockCatalog.Stacks.Remove(dockStackA); dockCatalog.Stacks.Remove(dockStackB); dockCatalog.StackDockWidth = 170; dockCatalog.StackDockTopmost = false;
            var backupFile = Path.Combine(Path.GetDirectoryName(host.Library.Repository.FilePath), "layout-backup.db"); host.Library.Repository.Backup(backupFile); var backup = new BackupBrowserWindow(host, backupFile); Layout(backup, 444, 280, "backup"); Check(Descendants((DependencyObject)backup.Content).OfType<System.Windows.Controls.Button>().Single(c => c.Content?.ToString() == "取消").IsCancel, "backup browser supports Escape cancel"); backup.Close();
            var about = new AboutWindow();
            var aboutTexts = Descendants((DependencyObject)about.Content).OfType<System.Windows.Controls.TextBlock>().Select(t => t.Text).ToArray();
            Check(aboutTexts.Contains("DeskPins") && aboutTexts.Any(t => t.Contains("作者 @zouv")), "about shows product name and author");
            Check(Descendants((DependencyObject)about.Content).OfType<System.Windows.Controls.Button>().Single(c => c.Content?.ToString() == "关闭").IsCancel, "about supports Escape close");
            Layout(about, 480, 220, "about"); about.Close();
            var switchA = host.Library.Create(); switchA.PlainText = "switch A"; host.Library.Save(switchA);
            var switchB = host.Library.Create(); switchB.PlainText = "switch B"; host.Library.Save(switchB);
            SelectCategory(categories, 1); manager.Refresh();
            notes.SelectedItem = switchA; Pump(manager);
            Check(ReferenceEquals(Field<Note>(manager, "editing"), switchA), "manager displays the selected note before switching");
            notes.SelectedItem = switchB;
            Check(ReferenceEquals(Field<Note>(manager, "editing"), switchA), "manager paints list selection before reloading preview content");
            Pump(manager);
            Check(ReferenceEquals(Field<Note>(manager, "editing"), switchB), "manager preview catches up with the latest selected note");
            var managerTextMenu = (System.Windows.Controls.ContextMenu)typeof(ManagerWindow).GetMethod("TextMenu", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance).Invoke(manager, null);
            var managerTextMenuItems = MenuItems(managerTextMenu.Items).Select(m => m.Header.ToString()).ToArray();
            Check((managerTextMenuItems.Contains(Ui.Text("设置全文格式…")) || managerTextMenuItems.Contains(Ui.Text("设置所选文字格式…"))) && new[] { "Markdown", Ui.Text("段落"), Ui.Text("插入"), Ui.Text("粗体"), Ui.Text("行内代码"), Ui.Text("引用"), Ui.Text("任务列表"), Ui.Text("代码块"), Ui.Text("查找…"), Ui.Text("高亮") }.All(label => managerTextMenuItems.Contains(label)), "manager text menu exposes the same editing actions as desktop notes");
            host.Library.Delete(switchA); host.Library.Delete(switchB);
            SelectCategory(categories, 8); manager.Refresh();
            Ui.LoadLanguage("en-US"); var englishManager = new ManagerWindow(host); Layout(englishManager, 900, 520, "manager-en"); var englishRailCaptions = Field<System.Windows.Controls.ListBox>(englishManager, "categories").Items.Cast<System.Windows.Controls.ListBoxItem>().Select(i => ((System.Windows.Controls.StackPanel)i.Content).Children.OfType<System.Windows.Controls.TextBlock>().Last()).ToArray(); Check(englishRailCaptions.Any(t => t.Text == "Search results"), "manager icon rail localizes captions"); var attachmentCaption = englishRailCaptions.Single(t => t.Text == "Attachments"); var attachmentMeasure = new System.Windows.Media.FormattedText(attachmentCaption.Text, System.Globalization.CultureInfo.GetCultureInfo("en-US"), FlowDirection.LeftToRight, new System.Windows.Media.Typeface("Segoe UI"), attachmentCaption.FontSize, System.Windows.Media.Brushes.Black, 1.0); Check(attachmentCaption.ActualWidth + .5 >= attachmentMeasure.WidthIncludingTrailingWhitespace, "manager icon rail fits long English labels (actual " + attachmentCaption.ActualWidth + ", needed " + attachmentMeasure.WidthIncludingTrailingWhitespace + ")"); englishManager.Close(); Ui.LoadLanguage("zh-CN");
            var sessionNote = host.Library.Create(); sessionNote.PlainText = "session ending"; sessionNote.Body = new byte[0]; host.Library.Save(sessionNote); host.Sync();
            var sessionWindow = host.Windows[sessionNote.Id];
            host.BeginSessionEnding();
            Check(host.SessionEnding, "session ending flag is set");
            sessionWindow.Close();
            host.Windows.Remove(sessionNote.Id);
            Check(sessionNote.State == NoteState.Desktop, "window close during session ending keeps the note on the desktop");
            host.CancelSessionEnding();
            Check(!host.SessionEnding, "cancelled session ending clears the flag");
            var messageNote = host.Library.Create(); messageNote.PlainText = "session message"; messageNote.Body = new byte[0]; host.Library.Save(messageNote); host.Sync();
            var messageWindow = host.Windows[messageNote.Id]; messageWindow.Show(); var messageHandle = new WindowInteropHelper(messageWindow).Handle;
            SendMessage(messageHandle, 0x0011, IntPtr.Zero, IntPtr.Zero);
            Check(host.SessionEnding, "WM_QUERYENDSESSION marks session ending");
            messageWindow.Close(); host.Windows.Remove(messageNote.Id);
            Check(messageNote.State == NoteState.Desktop, "window close after WM_QUERYENDSESSION keeps the note on the desktop");
            var cancelNote = host.Library.Create(); cancelNote.PlainText = "cancel ending"; cancelNote.Body = new byte[0]; host.Library.Save(cancelNote); host.Sync();
            var cancelWindow = host.Windows[cancelNote.Id]; cancelWindow.Show();
            host.BeginSessionEnding();
            SendMessage(new WindowInteropHelper(cancelWindow).Handle, 0x0016, IntPtr.Zero, IntPtr.Zero);
            Check(!host.SessionEnding, "WM_ENDSESSION without an ending session clears the flag");
            cancelWindow.Close(); host.Windows.Remove(cancelNote.Id);
            var userCloseNote = host.Library.Create(); userCloseNote.PlainText = "user close"; userCloseNote.Body = new byte[0]; host.Library.Save(userCloseNote); host.Library.Catalog.Settings.ConfirmClose = false; host.Sync();
            host.Selected.Clear();
            host.Windows[userCloseNote.Id].Close();
            Check(userCloseNote.State == NoteState.Closed, "window close outside session ending still closes the note");
            reminder.Close(); configuration.Close(); attachment.Close();
        }
    }
}
