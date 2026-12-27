using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Media;
using System.Net;
using System.Net.Mail;
using System.Net.Sockets;
using System.Runtime.Serialization;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using DeskPins.Core;

namespace DeskPins.App
{
    [DataContract]
    public sealed class Skin
    {
        [DataMember] public string TitleColor = "#527DA5", TitleTextColor = "#FFFFFF", BorderColor = "#666666";
        [DataMember] public List<SkinButton> Buttons = new List<SkinButton>();
    }
    [DataContract] public sealed class SkinButton { [DataMember] public string Text = "", Action = ""; }
    public sealed class AppHost : IDisposable
    {
        public readonly NoteLibrary Library;
        public readonly Dictionary<string, NoteWindow> Windows = new Dictionary<string, NoteWindow>();
        // 全局隐藏时保留已创建的窗口，复显不再重新加载内容；Windows 仍只包含当前可见窗口。
        private readonly Dictionary<string, NoteWindow> hiddenWindows = new Dictionary<string, NoteWindow>();
        public readonly HashSet<string> Selected = new HashSet<string>();
        private StackDockWindow stackDock;
        private readonly Dictionary<string, Skin> skins = new Dictionary<string, Skin>();
        private readonly bool testMode;
        private readonly HwndSource source;
        private System.Windows.Forms.NotifyIcon tray;
        private Timer timer;
        private ManagerWindow manager;
        private SettingsWindow settingsWindow;
        private string appliedLanguage;
        private bool syncPending, hidden, disposed, startupRestoring, visibilityChanging, storageFailed;
        private string solo = "";
        private TcpListener listener;
        private SoundPlayer sound;
        private Native.WinEventProc winEvent;
        private IntPtr winHook;
        private Native.WinEventProc foregroundEvent;
        private IntPtr foregroundHook;
        private IntPtr lastExternalForeground;
        private readonly HashSet<string> attachedVisible = new HashSet<string>();
        // 旧 → 新；末尾为最近聚焦的便签。同层窗口按此顺序前置，置顶层优先于普通层由系统保证。
        private readonly List<string> focusOrder = new List<string>();
        private readonly DispatcherTimer attachmentDebounce;
        public bool Exiting { get; private set; }
        public bool IsTestMode { get { return testMode; } }
        // 系统注销 / 关机期间窗口的关闭请求只保存数据，不能当成用户关闭便签；退出或会话结束后恢复为 false。
        public bool SessionEnding { get; private set; }
        public bool StorageFailed { get { return storageFailed; } }
        public string SoloId { get { return solo; } }
        public string DataDirectory { get { return Path.GetFullPath(Path.GetDirectoryName(Library.Repository.FilePath)); } }
        public readonly ApiService Api;
        public const string ControlWindowTitle = "DeskPinsMain";
        public const string ControlMessageName = "DeskPins.Control";
        private const int ControlToggleManage = 1;
        private const int ControlNewNote = 2;
        private const int ControlToggleAll = 3;
        private const long ControlMagic = 0x44504D31;
        private static readonly uint ControlMessage = Native.RegisterWindowMessage(ControlMessageName);
        public long WindowCreationMilliseconds;
        public static readonly Dictionary<string, string> DefaultShortcuts = new Dictionary<string, string>
        {
            {"paste","Ctrl+V"},{"copy","Ctrl+C"},{"cut","Ctrl+X"},{"cycle","Ctrl+Tab"},{"cycle-back","Ctrl+Shift+Tab"},{"new","Ctrl+N"},{"new-color","Ctrl+Shift+N"},{"close","Ctrl+D"},{"delete","Ctrl+Shift+D"},{"top","Ctrl+T"},{"title","Ctrl+Shift+T"},{"lock","Ctrl+Shift+L"},{"roll","Alt+R"},{"solo","Ctrl+Shift+Y"},
            {"alarm","Ctrl+Shift+A"},{"sleep","Ctrl+L"},{"repeat","Ctrl+Shift+O"},{"tomorrow","Ctrl+G"},{"manage","Ctrl+M"},{"settings","Ctrl+O"},
            {"save","Ctrl+S"},{"save-all","Ctrl+Shift+S"},{"print","Ctrl+P"},{"find","Ctrl+F"},{"find-next","F3"},{"paste-plain","Ctrl+Shift+V"},{"copy-plain","Ctrl+Shift+C"},
            {"convert-image","Ctrl+Shift+K"},{"bold","Ctrl+B"},{"italic","Ctrl+I"},{"underline","Ctrl+U"},{"strike","Ctrl+H"},{"bullets","Ctrl+Shift+B"},{"checkbox","Alt+C"},{"link","Ctrl+Shift+H"},{"date","Ctrl+K"},{"rule","Ctrl+Enter"},{"undo","Ctrl+Z"},{"redo","Ctrl+Shift+Z"},{"size","Ctrl+Shift+X"},{"width","Ctrl+W"},{"skin","Alt+S"},
            {"transfer","Ctrl+E"},{"source","Ctrl+Shift+E"},{"log","Ctrl+Shift+G"},{"send-many","Ctrl+Shift+M"},{"reply","Ctrl+R"},{"reply-secret","Ctrl+Shift+R"},{"quote","Ctrl+Shift+U"},{"width-left","Ctrl+Shift+W"},{"format-copy","Alt+F"},{"format-paste","Alt+V"},{"skin-reset","Alt+Shift+S"}
        };
        public static readonly string[] ShortcutOrder =
        {
            "paste", "copy", "cut", "cycle", "cycle-back", "new", "new-color", "close", "delete", "top", "title", "lock", "roll", "solo",
            "alarm", "sleep", "repeat", "tomorrow", "manage", "settings", "save", "save-all", "print", "find", "find-next",
            "paste-plain", "copy-plain", "convert-image", "bold", "italic", "underline", "strike", "bullets", "checkbox", "link", "date",
            "rule", "undo", "redo", "size", "width", "skin", "transfer", "source", "log", "send-many", "reply",
            "reply-secret", "quote", "width-left", "format-copy", "format-paste", "skin-reset"
        };
        public AppHost(string dataDirectory, bool testMode = false)
        {
            this.testMode = testMode; Directory.CreateDirectory(dataDirectory); Library = new NoteLibrary(Path.Combine(dataDirectory, "deskpins.db")); Ui.LoadLanguage(Library.Catalog.Settings.Language); appliedLanguage = Ui.CurrentLanguage;
            source = new HwndSource(new HwndSourceParameters(ControlWindowTitle) { Width = 0, Height = 0, WindowStyle = 0 }); source.AddHook(Messages);
            Api = new ApiService(this, dataDirectory);
            attachmentDebounce = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(180) }; attachmentDebounce.Tick += (s, e) => { attachmentDebounce.Stop(); UpdateAttachments(); };
            Library.Changed += QueueSync; Library.PreparingChange += FlushNote; Library.Alarm += n => { Sync(); NoteWindow w; if (Windows.TryGetValue(n.Id, out w)) w.StartAlarm(); };
            Library.Woke += n => PlayWakeSound();
            if (!testMode) { BuildTray(); Api.Start(); ApplySettings(); Microsoft.Win32.SystemEvents.PowerModeChanged += PowerChanged; Schedule(); }
        }
        public void Start() { startupRestoring = true; var s = Library.Catalog.Settings; hidden = s.StartHidden; UpdateAttachments(); if (Library.Notes.Count == 0) { if (s.StartHidden) Library.Create(); else New(); } Sync(); Library.Tick(DateTime.UtcNow); }
        private IntPtr Messages(IntPtr h, int msg, IntPtr w, IntPtr l, ref bool handled)
        {
            // 隐藏的 HwndSource 也是顶层窗口，会收到会话结束广播；先于各便签窗口标记，避免窗口关闭被误判为用户关闭便签。
            if (msg == 0x0011) { BeginSessionEnding(); return IntPtr.Zero; }
            if (msg == 0x0016) { if (w.ToInt64() != 0) { BeginSessionEnding(); Application.Current.Dispatcher.BeginInvoke(new Action(() => { try { Exit(); } catch (Exception ex) { Log(ex.Message); } }), DispatcherPriority.Send); } else CancelSessionEnding(); return IntPtr.Zero; }
            if (ControlMessage != 0 && msg == (int)ControlMessage && l.ToInt64() == ControlMagic)
            {
                int action = w.ToInt32();
                if (action == ControlToggleManage) ToggleManage(); else if (action == ControlNewNote) New(); else if (action == ControlToggleAll) ToggleAll();
                handled = true;
                return IntPtr.Zero;
            }
            if (msg == 0x312) { int id = w.ToInt32(); if (id == 1) New(); else if (id == 2) ToggleAll(); else if (id == 3) ToggleManage(); handled = true; }
            if (msg == 0x4A) { try { var cds = (CopyData)System.Runtime.InteropServices.Marshal.PtrToStructure(l, typeof(CopyData)); if (cds.Size > 0 && cds.Size < Transfer.MaxPacket) { var bytes = new byte[cds.Size]; System.Runtime.InteropServices.Marshal.Copy(cds.Data, bytes, 0, bytes.Length); string command = Encoding.UTF8.GetString(bytes).TrimEnd('\0'); if (command == "api do register" || command == "do register") Api.Register(w); if (command == "api do deregister" || command == "do deregister") Api.Deregister(w); var response = Api.Execute(command); Api.ReplyCopyData(w, cds.Tag, response); if (response == "000 exiting") Application.Current.Dispatcher.BeginInvoke(new Action(Exit)); handled = true; return new IntPtr(1); } } catch (Exception ex) { Log(ex.Message); } }
            return IntPtr.Zero;
        }
        [System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Sequential)] public struct CopyData { public IntPtr Tag; public int Size; public IntPtr Data; }
        // 会话结束前同步落盘；窗口随后由系统关闭或异步 Exit 关闭时，ClosingWindow 不再调用 CloseNotes。
        public void BeginSessionEnding()
        {
            if (SessionEnding || Exiting) return;
            SessionEnding = true;
            try { FlushAll(); Library.SaveCatalog(); } catch (Exception ex) { Log(ex.Message); }
        }
        public void CancelSessionEnding() { SessionEnding = false; }
        public void QueueSync() { if (syncPending || Exiting) return; syncPending = true; Application.Current.Dispatcher.BeginInvoke(new Action(() => { syncPending = false; Sync(); if (!testMode) Schedule(); }), DispatcherPriority.Background); }
        public void Sync()
        {
            if (Exiting) return; int created = 0; bool remaining = false;
            Note soloNote;
            if (solo != "" && (!Library.Notes.TryGetValue(solo, out soloNote) || soloNote.State != NoteState.Desktop)) solo = "";
            foreach (var n in Library.Notes.Values.ToArray())
            {
                bool baseEligible = NoteBaseEligible(n);
                bool groupActive = string.IsNullOrEmpty(n.TabGroupId) || IsGroupActive(n);
                bool visible = baseEligible && groupActive && !hidden; NoteWindow window;
                bool cache = baseEligible && (hidden || !groupActive);
                if (visible)
                {
                    if (Windows.TryGetValue(n.Id, out window)) { window.RefreshAppearance(); continue; }
                    if (hiddenWindows.TryGetValue(n.Id, out window))
                    {
                        hiddenWindows.Remove(n.Id); Windows.Add(n.Id, window); window.ApplyModel();
                        if (!testMode) window.Show();
                        continue;
                    }
                    if (startupRestoring && created >= 1) { remaining = true; continue; }
                    created++; var measure = Stopwatch.StartNew(); window = new NoteWindow(this, n); WindowCreationMilliseconds += measure.ElapsedMilliseconds; Windows.Add(n.Id, window); if (!testMode) window.Show();
                }
                else if (cache)
                {
                    if (Windows.TryGetValue(n.Id, out window))
                    {
                        Windows.Remove(n.Id);
                        if (window.Alarming) window.CloseInternal(n.State == NoteState.Desktop);
                        else { hiddenWindows[n.Id] = window; window.Hide(); }
                    }
                }
                else
                {
                    if (Windows.TryGetValue(n.Id, out window)) { Windows.Remove(n.Id); window.CloseInternal(n.State == NoteState.Desktop); }
                    if (hiddenWindows.TryGetValue(n.Id, out window)) { hiddenWindows.Remove(n.Id); window.CloseInternal(false); }
                }
            }
            foreach (var id in Windows.Keys.Where(id => !Library.Notes.ContainsKey(id)).ToArray()) { var w = Windows[id]; Windows.Remove(id); w.CloseInternal(false); }
            foreach (var id in hiddenWindows.Keys.Where(id => !Library.Notes.ContainsKey(id)).ToArray()) { var w = hiddenWindows[id]; hiddenWindows.Remove(id); w.CloseInternal(false); }
            focusOrder.RemoveAll(id => !Library.Notes.ContainsKey(id));
            if (Library.Catalog.Stacks.Count > 0)
            {
                if (stackDock == null) stackDock = new StackDockWindow(this);
                stackDock.Refresh();
                if (!testMode)
                {
                    bool shouldShow = !hidden && solo == "";
                    if (shouldShow && !stackDock.IsVisible) stackDock.Show();
                    else if (!shouldShow && stackDock.IsVisible) stackDock.Hide();
                    // 桌面上没有任何可用便签时，显示便签快捷键后唯一可见内容是 Stack 栏，需要主动前置避免被其他窗口遮住。
                    if (shouldShow && stackDock.IsVisible && Windows.Count == 0) Native.RaiseNoActivate(stackDock);
                }
            }
            else if (stackDock != null) { stackDock.Close(); stackDock = null; }
            if (startupRestoring) { if (remaining) QueueSync(); else startupRestoring = false; }
            if (tray != null) tray.Text = hidden ? "DeskPins · " + Ui.Text("便签已隐藏") : "DeskPins · " + Library.Notes.Count + " " + Ui.Text("张便签");
        }
        private bool SoloAllows(Note n)
        {
            if (solo == "" || solo == n.Id) return true;
            if (string.IsNullOrEmpty(n.TabGroupId)) return false;
            Note soloNote;
            return Library.Notes.TryGetValue(solo, out soloNote) && soloNote.TabGroupId == n.TabGroupId;
        }
        private bool NoteBaseEligible(Note n)
        {
            return n.State == NoteState.Desktop && SoloAllows(n) && (n.Attachment == null || attachedVisible.Contains(n.Id)) && (n.StackId == "" || Library.Catalog.Stacks.Any(s => s.Id == n.StackId && s.Expanded));
        }
        private bool NoteEligible(Note n) { return NoteBaseEligible(n) && (string.IsNullOrEmpty(n.TabGroupId) || IsGroupActive(n)); }
        public List<Note> TabGroupMembers(string groupId)
        {
            if (string.IsNullOrEmpty(groupId)) return new List<Note>();
            return Library.Notes.Values.Where(n => n.TabGroupId == groupId && n.State == NoteState.Desktop)
                .OrderBy(n => n.TabOrder).ThenBy(n => n.Number).ThenBy(n => n.Id, StringComparer.Ordinal).ToList();
        }
        private string GroupActiveId(string groupId, List<Note> members)
        {
            if (string.IsNullOrEmpty(groupId) || members == null || members.Count == 0) return "";
            string active;
            if (!Library.Catalog.TabGroupActive.TryGetValue(groupId, out active) || !members.Any(m => m.Id == active))
            {
                active = members[0].Id;
                Library.Catalog.TabGroupActive[groupId] = active;
            }
            return active;
        }
        public string ActiveGroupTabId(string groupId) { return GroupActiveId(groupId, TabGroupMembers(groupId)); }
        private bool IsGroupActive(Note n)
        {
            if (string.IsNullOrEmpty(n.TabGroupId)) return true;
            return ActiveGroupTabId(n.TabGroupId) == n.Id;
        }
        private void SyncGroupStack(List<Note> ordered)
        {
            if (ordered == null || ordered.Count == 0) return;
            string stackId = ordered[0].StackId;
            foreach (var member in ordered)
            {
                if (member.StackId != stackId) { member.StackId = stackId; Library.Save(member); }
            }
        }
        private void AssignTabGroup(List<Note> ordered, string groupId)
        {
            for (int i = 0; i < ordered.Count; i++)
            {
                var member = ordered[i];
                if (member.TabGroupId != groupId || member.TabOrder != i)
                {
                    member.TabGroupId = groupId; member.TabOrder = i; Library.Save(member);
                }
            }
            SyncGroupStack(ordered);
        }
        private sealed class GroupGeometrySnapshot
        {
            public string ActiveId;
            public double Left, Top, Width, Height;
            public bool Rolled;
        }
        private GroupGeometrySnapshot CaptureGroupGeometry(string groupId)
        {
            if (string.IsNullOrEmpty(groupId)) return null;
            var members = TabGroupMembers(groupId);
            if (members.Count == 0) return null;
            string activeId = GroupActiveId(groupId, members);
            var active = members.FirstOrDefault(m => m.Id == activeId);
            NoteWindow window;
            if (active == null || (!Windows.TryGetValue(active.Id, out window) && !hiddenWindows.TryGetValue(active.Id, out window))) return null;
            return new GroupGeometrySnapshot { ActiveId = active.Id, Left = window.Left, Top = window.Top, Width = window.Width, Height = window.Height, Rolled = active.Rolled };
        }
        private void ApplyGroupGeometry(Note active, GroupGeometrySnapshot snapshot)
        {
            if (active == null || snapshot == null || active.Id == snapshot.ActiveId) return;
            active.Left = snapshot.Left; active.Top = snapshot.Top; active.Width = snapshot.Width;
            active.Rolled = snapshot.Rolled;
            if (!active.Rolled) { active.Height = snapshot.Height; active.ExpandedHeight = snapshot.Height; }
        }
        // 组的活动页签变化（搬出 / 合并 / 移出）时，把原组窗口的几何保留给新的活动页签，避免整组窗口跳回旧尺寸位置。
        private void NormalizeGroup(string groupId, GroupGeometrySnapshot geometry = null)
        {
            if (string.IsNullOrEmpty(groupId)) return;
            var members = TabGroupMembers(groupId);
            if (members.Count <= 1)
            {
                if (members.Count == 1)
                {
                    var single = members[0]; single.TabGroupId = ""; single.TabOrder = 0;
                    ApplyGroupGeometry(single, geometry);
                    Library.Save(single);
                }
                Library.Catalog.TabGroupActive.Remove(groupId);
                return;
            }
            for (int i = 0; i < members.Count; i++) if (members[i].TabOrder != i) { members[i].TabOrder = i; Library.Save(members[i]); }
            SyncGroupStack(members);
            string activeId = GroupActiveId(groupId, members);
            Library.Catalog.TabGroupActive[groupId] = activeId;
            if (geometry != null && activeId != geometry.ActiveId)
            {
                var active = members.FirstOrDefault(m => m.Id == activeId);
                if (active != null) { ApplyGroupGeometry(active, geometry); Library.Save(active); }
            }
        }
        public void SetNoteStack(Note n, string stackId)
        {
            if (n == null) return;
            FlushNote(n);
            var targets = string.IsNullOrEmpty(n.TabGroupId) ? new List<Note> { n } : TabGroupMembers(n.TabGroupId);
            if (targets.Count == 0) targets.Add(n);
            foreach (var member in targets) if (member.StackId != stackId) { member.StackId = stackId; Library.Save(member); }
            Sync();
        }
        public void CreateTabGroup(IEnumerable<Note> notes)
        {
            var list = notes == null ? new List<Note>() : notes.Where(n => n != null && Library.Notes.ContainsKey(n.Id) && n.State == NoteState.Desktop).Distinct().ToList();
            if (list.Count < 2) return;
            FlushAll();
            var oldGroups = new HashSet<string>(list.Where(n => !string.IsNullOrEmpty(n.TabGroupId)).Select(n => n.TabGroupId));
            var oldGeometries = new Dictionary<string, GroupGeometrySnapshot>();
            foreach (var old in oldGroups) oldGeometries[old] = CaptureGroupGeometry(old);
            string groupId = Guid.NewGuid().ToString("N");
            AssignTabGroup(list, groupId);
            var activeMember = list.FirstOrDefault(n => Windows.ContainsKey(n.Id));
            Library.Catalog.TabGroupActive[groupId] = activeMember != null ? activeMember.Id : list[0].Id;
            foreach (var old in oldGroups) { GroupGeometrySnapshot geometry; oldGeometries.TryGetValue(old, out geometry); NormalizeGroup(old, geometry); }
            Library.SaveCatalog();
            Sync();
        }
        public void AddNoteToGroup(Note note, Note target)
        {
            if (note == null || target == null || note.Id == target.Id) return;
            if (note.State != NoteState.Desktop || target.State != NoteState.Desktop) return;
            if (!string.IsNullOrEmpty(target.TabGroupId) && target.TabGroupId == note.TabGroupId) return;
            FlushNote(note); FlushNote(target);
            string oldGroup = note.TabGroupId;
            var oldGeometry = CaptureGroupGeometry(oldGroup);
            if (!string.IsNullOrEmpty(oldGroup)) { note.TabGroupId = ""; note.TabOrder = 0; Library.Save(note); }
            if (string.IsNullOrEmpty(target.TabGroupId))
            {
                string groupId = Guid.NewGuid().ToString("N");
                AssignTabGroup(new List<Note> { target, note }, groupId);
                Library.Catalog.TabGroupActive[groupId] = target.Id;
            }
            else
            {
                string groupId = target.TabGroupId;
                var members = TabGroupMembers(groupId);
                int index = members.FindIndex(m => m.Id == target.Id);
                int insert = index < 0 ? members.Count : index + 1;
                members.Insert(Math.Max(0, Math.Min(insert, members.Count)), note);
                AssignTabGroup(members, groupId);
                GroupActiveId(groupId, members);
            }
            if (!string.IsNullOrEmpty(oldGroup)) NormalizeGroup(oldGroup, oldGeometry);
            Library.SaveCatalog();
            Sync();
        }
        public void ActivateGroupTab(Note current, string targetId)
        {
            if (current == null || string.IsNullOrEmpty(current.TabGroupId)) return;
            string groupId = current.TabGroupId;
            var target = TabGroupMembers(groupId).FirstOrDefault(m => m.Id == targetId);
            if (target == null || target.Id == current.Id) return;
            FlushNote(current);
            NoteWindow window;
            if (Windows.TryGetValue(current.Id, out window))
            {
                target.Left = window.Left; target.Top = window.Top; target.Width = window.Width;
                target.Rolled = current.Rolled;
                if (!target.Rolled) { target.Height = window.Height; target.ExpandedHeight = window.Height; }
            }
            Library.Catalog.TabGroupActive[groupId] = target.Id;
            Library.Save(target);
            Library.SaveCatalog();
            Sync();
            if (!testMode && Windows.TryGetValue(target.Id, out window))
            {
                Native.ActivateWindow(window);
                if (window.TextEditor != null) window.TextEditor.Focus(); else if (window.ImageEditor != null) window.ImageEditor.Focus();
            }
        }
        public void MoveTabRelativeTo(string sourceId, string targetId, bool after)
        {
            Note source, target;
            if (!Library.Notes.TryGetValue(sourceId ?? "", out source) || source.State != NoteState.Desktop) return;
            if (!Library.Notes.TryGetValue(targetId ?? "", out target) || target.State != NoteState.Desktop || target.Id == source.Id) return;
            FlushNote(source); FlushNote(target);
            string sourceGroup = source.TabGroupId, targetGroup = target.TabGroupId;
            if (!string.IsNullOrEmpty(sourceGroup) && sourceGroup == targetGroup)
            {
                var ordered = TabGroupMembers(sourceGroup);
                ordered.RemoveAll(m => m.Id == source.Id);
                int targetIndex = ordered.FindIndex(m => m.Id == target.Id);
                if (targetIndex < 0) targetIndex = ordered.Count - 1;
                int insert = after ? targetIndex + 1 : targetIndex;
                ordered.Insert(Math.Max(0, Math.Min(insert, ordered.Count)), source);
                AssignTabGroup(ordered, sourceGroup);
                Library.SaveCatalog(); Sync(); return;
            }
            string oldGroup = sourceGroup;
            var oldGeometry = CaptureGroupGeometry(oldGroup);
            if (!string.IsNullOrEmpty(oldGroup)) { source.TabGroupId = ""; source.TabOrder = 0; Library.Save(source); }
            if (string.IsNullOrEmpty(targetGroup))
            {
                string groupId = Guid.NewGuid().ToString("N");
                var ordered = after ? new List<Note> { target, source } : new List<Note> { source, target };
                AssignTabGroup(ordered, groupId);
                Library.Catalog.TabGroupActive[groupId] = target.Id;
            }
            else
            {
                var members = TabGroupMembers(targetGroup);
                int targetIndex = members.FindIndex(m => m.Id == target.Id);
                if (targetIndex < 0) targetIndex = members.Count - 1;
                int insert = after ? targetIndex + 1 : targetIndex;
                members.Insert(Math.Max(0, Math.Min(insert, members.Count)), source);
                AssignTabGroup(members, targetGroup);
                GroupActiveId(targetGroup, members);
            }
            if (!string.IsNullOrEmpty(oldGroup)) NormalizeGroup(oldGroup, oldGeometry);
            Library.SaveCatalog();
            Sync();
        }
        public void MoveTabToGroupEnd(string sourceId, string targetNoteId)
        {
            Note source, target;
            if (!Library.Notes.TryGetValue(sourceId ?? "", out source) || source.State != NoteState.Desktop) return;
            if (!Library.Notes.TryGetValue(targetNoteId ?? "", out target) || target.State != NoteState.Desktop) return;
            if (string.IsNullOrEmpty(target.TabGroupId)) { MoveTabRelativeTo(sourceId, targetNoteId, true); return; }
            if (source.Id == target.Id) return;
            FlushNote(source); FlushNote(target);
            string destinationGroup = target.TabGroupId, oldGroup = source.TabGroupId;
            if (oldGroup == destinationGroup)
            {
                var ordered = TabGroupMembers(destinationGroup);
                ordered.RemoveAll(m => m.Id == source.Id);
                ordered.Add(source);
                AssignTabGroup(ordered, destinationGroup);
                Library.SaveCatalog(); Sync(); return;
            }
            var oldGeometry = CaptureGroupGeometry(oldGroup);
            if (!string.IsNullOrEmpty(oldGroup)) { source.TabGroupId = ""; source.TabOrder = 0; Library.Save(source); }
            var members = TabGroupMembers(destinationGroup);
            members.Add(source);
            AssignTabGroup(members, destinationGroup);
            GroupActiveId(destinationGroup, members);
            if (!string.IsNullOrEmpty(oldGroup)) NormalizeGroup(oldGroup, oldGeometry);
            Library.SaveCatalog();
            Sync();
        }
        public void MergeNoteInto(Note source, Note target, int insertIndex = -1)
        {
            if (source == null || target == null || source.Id == target.Id) return;
            if (source.State != NoteState.Desktop || target.State != NoteState.Desktop) return;
            if (!string.IsNullOrEmpty(source.TabGroupId) && source.TabGroupId == target.TabGroupId) return;
            FlushNote(source); FlushNote(target);
            var moving = string.IsNullOrEmpty(source.TabGroupId) ? new List<Note> { source } : TabGroupMembers(source.TabGroupId);
            moving = moving.Where(m => m.Id != target.Id).ToList();
            if (moving.Count == 0) return;
            string oldGroup = source.TabGroupId;
            var oldGeometry = CaptureGroupGeometry(oldGroup);
            foreach (var member in moving) { member.TabGroupId = ""; member.TabOrder = 0; Library.Save(member); }
            string destinationGroup;
            if (string.IsNullOrEmpty(target.TabGroupId))
            {
                destinationGroup = Guid.NewGuid().ToString("N");
                var ordered = new List<Note> { target };
                ordered.AddRange(moving);
                AssignTabGroup(ordered, destinationGroup);
                Library.Catalog.TabGroupActive[destinationGroup] = target.Id;
            }
            else
            {
                destinationGroup = target.TabGroupId;
                var ordered = TabGroupMembers(destinationGroup);
                string existingActive = GroupActiveId(destinationGroup, ordered);
                int slot = insertIndex >= 0 && insertIndex <= ordered.Count ? insertIndex : ordered.FindIndex(m => m.Id == target.Id) + 1;
                if (slot < 0) slot = ordered.Count;
                ordered.InsertRange(Math.Max(0, Math.Min(slot, ordered.Count)), moving);
                AssignTabGroup(ordered, destinationGroup);
                Library.Catalog.TabGroupActive[destinationGroup] = ordered.Any(m => m.Id == existingActive) ? existingActive : target.Id;
            }
            if (!string.IsNullOrEmpty(oldGroup) && oldGroup != destinationGroup) NormalizeGroup(oldGroup, oldGeometry);
            Library.SaveCatalog();
            Sync();
        }
        public void UpdateTitleDragIndicator(NoteWindow source, int screenX, int screenY)
        {
            NoteWindow target = null;
            foreach (var w in Windows.Values)
            {
                if (ReferenceEquals(w, source) || !w.IsVisible) continue;
                if (Native.IsTitleBarPoint(w, screenX, screenY, NoteWindow.TitleBarHeight)) { target = w; break; }
            }
            foreach (var w in Windows.Values) if (!ReferenceEquals(w, target)) w.HideDropIndicator();
            if (target == null) return;
            double x;
            if (Native.TryGetCursorInWindow(target, out x, out _)) target.ShowDropIndicatorFromWindowX(x);
        }
        public void HideTitleDragIndicators() { foreach (var w in Windows.Values) w.HideDropIndicator(); }
        public bool TryMergeDraggedWindow(NoteWindow source)
        {
            if (source == null) return false;
            int x, y;
            if (!Native.TryGetCursorPoint(out x, out y)) return false;
            var target = Windows.Values.FirstOrDefault(w => !ReferenceEquals(w, source) && w.IsVisible && Native.IsTitleBarPoint(w, x, y, NoteWindow.TitleBarHeight));
            if (target == null) return false;
            int slot = -1;
            double windowX;
            if (!string.IsNullOrEmpty(target.Note.TabGroupId) && Native.TryGetCursorInWindow(target, out windowX, out _)) slot = target.DropSlotFromWindowX(windowX);
            HideTitleDragIndicators();
            MergeNoteInto(source.Note, target.Note, slot);
            return true;
        }
        public void DetachGroupTab(string noteId, Point? position)
        {
            Note n;
            if (!Library.Notes.TryGetValue(noteId ?? "", out n) || string.IsNullOrEmpty(n.TabGroupId)) return;
            FlushNote(n);
            string oldGroup = n.TabGroupId;
            var oldGeometry = CaptureGroupGeometry(oldGroup);
            NoteWindow window;
            if (Windows.TryGetValue(n.Id, out window) || hiddenWindows.TryGetValue(n.Id, out window))
            {
                n.Width = window.Width;
                if (!n.Rolled) { n.Height = window.Height; n.ExpandedHeight = window.Height; }
                n.Left = position.HasValue ? position.Value.X : window.Left + 24;
                n.Top = position.HasValue ? position.Value.Y : window.Top + 44;
            }
            n.TabGroupId = ""; n.TabOrder = 0;
            Library.Save(n);
            NormalizeGroup(oldGroup, oldGeometry);
            Library.SaveCatalog();
            Sync();
            if (!testMode && Windows.TryGetValue(n.Id, out window))
            {
                Native.ActivateWindow(window);
                if (window.TextEditor != null) window.TextEditor.Focus(); else if (window.ImageEditor != null) window.ImageEditor.Focus();
            }
        }
        public Note New(NoteKind? kind = null, bool paste = false) { hidden = false; solo = ""; var n = Library.Create(kind ?? Library.Catalog.Settings.DefaultKind); Sync(); Focus(n); if (paste) { NoteWindow w; if (Windows.TryGetValue(n.Id, out w)) Paste(w); } return n; }
        public void Focus(Note n)
        {
            hidden = false; solo = "";
            if (n.State != NoteState.Desktop) Library.Move(n, NoteState.Desktop);
            if (!string.IsNullOrEmpty(n.TabGroupId))
            {
                var members = TabGroupMembers(n.TabGroupId);
                if (members.Count > 0 && GroupActiveId(n.TabGroupId, members) != n.Id)
                {
                    Library.Catalog.TabGroupActive[n.TabGroupId] = n.Id;
                    Library.SaveCatalog();
                }
            }
            var stack = Library.Catalog.Stacks.FirstOrDefault(s => s.Id == n.StackId); if (stack != null) stack.Expanded = true; Sync(); NoteWindow w; if (Windows.TryGetValue(n.Id, out w)) { if (!testMode) { w.Show(); Native.ShowWindow(new WindowInteropHelper(w).Handle, 5); w.Activate(); } if (w.TextEditor != null) w.TextEditor.Focus(); else if (w.ImageEditor != null) w.ImageEditor.Focus(); } BringStacksForward();
        }
        public void Cycle(Note n, int step) { var notes = Windows.Values.Select(w => w.Note).ToList(); int i = notes.FindIndex(x => x.Id == n.Id); if (notes.Count > 0) Focus(notes[(i + step + notes.Count) % notes.Count]); }
        public void ReloadWindow(Note n) { NoteWindow w; if (Windows.TryGetValue(n.Id, out w) || hiddenWindows.TryGetValue(n.Id, out w)) w.ReloadContent(); }
        public void ReloadPosition(Note n) { NoteWindow w; if (Windows.TryGetValue(n.Id, out w) || hiddenWindows.TryGetValue(n.Id, out w)) w.ApplyModel(); }
        public void CloseNotes(Note n) { if (Library.Catalog.Settings.ConfirmClose && !Ui.Confirm(Ui.Text("关闭便签？"))) return; foreach (var target in Targets(n)) Library.Move(target, NoteState.Closed); }
        public void DeleteNotes(Note n) { var targets = Targets(n).ToArray(); if (Ui.Confirm(string.Format(Ui.Text("永久删除 {0} 张便签？此操作无法恢复。"), targets.Length))) foreach (var target in targets) Library.Delete(target); }
        public IEnumerable<Note> Targets(Note n) { return Selected.Contains(n.Id) ? Selected.Where(Library.Notes.ContainsKey).Select(id => Library.Notes[id]).ToArray() : new[] { n }; }
        public void Select(Note n, bool touching)
        {
            Selected.Clear(); if (n != null) { Selected.Add(n.Id); if (touching) { bool changed; do { changed = false; foreach (var candidate in Library.Notes.Values.Where(x => x.State == NoteState.Desktop && x.Topmost == n.Topmost && !Selected.Contains(x.Id))) { var rect = new Rect(candidate.Left - 3, candidate.Top - 3, candidate.Width + 6, candidate.Height + 6); if (Selected.Select(id => Library.Notes[id]).Any(x => rect.IntersectsWith(new Rect(x.Left, x.Top, x.Width, x.Height)))) { Selected.Add(candidate.Id); changed = true; } } } while (changed); } }
            foreach (var w in Windows.Values) w.RefreshAppearance();
            if (n != null) BringStacksForward();
        }
        public void MoveSelected(NoteWindow active, double dx, double dy) { foreach (var id in Selected.Where(id => id != active.Note.Id).ToArray()) { NoteWindow w; if (Windows.TryGetValue(id, out w)) w.MoveBy(dx, dy); } }
        public void SnapAfterDrag(NoteWindow active, bool alt)
        {
            if (!(Library.Catalog.Settings.Snap ^ alt)) return;
            double x = active.Left, y = active.Top; double distance = Math.Max(0, Library.Catalog.Settings.SnapDistance), gap = Math.Max(0, Library.Catalog.Settings.SnapGap);
            var edges = Windows.Values.Where(v => v != active && !Selected.Contains(v.Note.Id)).Select(v => new Rect(v.Left, v.Top, v.Width, v.Height)).ToList();
            foreach (var r in edges)
            {
                foreach (var value in new[] { r.Left, r.Right, r.Left - active.Width, r.Right - active.Width, r.Right + gap, r.Left - active.Width - gap }) if (Math.Abs(x - value) < distance) x = value;
                foreach (var value in new[] { r.Top, r.Bottom, r.Top - active.Height, r.Bottom - active.Height, r.Bottom + gap, r.Top - active.Height - gap }) if (Math.Abs(y - value) < distance) y = value;
            }
            var workArea = SystemParameters.WorkArea;
            foreach (var value in new[] { workArea.Left, workArea.Right, workArea.Left - active.Width, workArea.Right - active.Width }) if (Math.Abs(x - value) < distance) x = value;
            foreach (var value in new[] { workArea.Top, workArea.Bottom, workArea.Top - active.Height, workArea.Bottom - active.Height }) if (Math.Abs(y - value) < distance) y = value;
            double dx = x - active.Left, dy = y - active.Top;
            if (Math.Abs(dx) < .01 && Math.Abs(dy) < .01) return;
            var targets = Selected.Where(Windows.ContainsKey).Select(id => Windows[id]).ToList();
            if (!targets.Contains(active)) targets.Add(active);
            foreach (var w in targets) w.MoveBy(dx, dy);
        }
        public void BringStacksForward()
        {
            if (testMode) return;
            if (stackDock != null) stackDock.BringForward();
        }
        // 便签激活时更新聚焦顺序，并保证它排在同类窗口最前；不能按字典顺序前置全部窗口，否则刚点击的便签会被后遍历到的便签盖住。
        public void NoteActivated(NoteWindow window)
        {
            if (window == null) return;
            RememberFocus(window.Note.Id);
            if (Library.Catalog.Settings.ClickMakesVisible) ShowAllNotes(window);
            else if (!testMode) Native.RaiseNoActivate(window);
        }
        private void RememberFocus(string id)
        {
            focusOrder.Remove(id); focusOrder.Add(id);
        }
        private void RaiseInFocusOrder()
        {
            foreach (var id in focusOrder.ToArray()) { NoteWindow window; if (Windows.TryGetValue(id, out window) && window.IsVisible) Native.RaiseNoActivate(window); }
            foreach (var window in Windows.Values.Where(w => w.IsVisible && !focusOrder.Contains(w.Note.Id)).ToArray()) Native.RaiseNoActivate(window);
        }
        public void ShowAllNotes(NoteWindow active = null)
        {
            if (visibilityChanging) return;
            visibilityChanging = true;
            try
            {
                hidden = false; solo = ""; Sync();
                if (!testMode)
                {
                    // Sync 期间新显示的窗口可能抢占激活并改写顺序，最后再把触发本次显示的便签放回末尾。
                    if (active != null) RememberFocus(active.Note.Id);
                    RaiseInFocusOrder();
                    if (active != null && !active.IsActive) active.Activate();
                }
                BringStacksForward();
            }
            finally { visibilityChanging = false; }
        }
        public void SaveSelected() { foreach (var id in Selected.ToArray()) { Note n; if (Library.Notes.TryGetValue(id, out n)) Library.Save(n); } }
        public void SetColor(Note n) { var c = Ui.Color(n.Color); if (c == null) return; foreach (var target in Targets(n)) { target.Color = c; Library.Save(target); } foreach (var w in Windows.Values) w.RefreshAppearance(); }
        public void Solo(Note n) { FlushAll(); solo = solo == n.Id ? "" : n.Id; Sync(); }
        public void ToggleAll()
        {
            FlushAll(); visibilityChanging = true;
            try { hidden = !hidden; Sync(); }
            finally { visibilityChanging = false; }
        }
        public void SetHidden(bool value) { if (hidden != value) ToggleAll(); }
        public bool Hidden { get { return hidden; } }
        public void Rescue() { foreach (var n in Library.Notes.Values.Where(n => n.State == NoteState.Desktop)) { FlushNote(n); var b = Native.Clamp(new Rect(n.Left, n.Top, n.Width, n.Height)); n.Left = b.Left; n.Top = b.Top; Library.Save(n); ReloadPosition(n); } }
        public void BringForward()
        {
            hidden = false; Sync(); if (testMode) return;
            foreach (var w in Windows.Values.ToArray()) { w.Show(); Native.ShowWindow(new WindowInteropHelper(w).Handle, 5); }
            RaiseInFocusOrder();
            NoteWindow active = null;
            for (int i = focusOrder.Count - 1; i >= 0 && active == null; i--) Windows.TryGetValue(focusOrder[i], out active);
            if (active == null) active = Windows.Values.LastOrDefault();
            if (active != null) active.Activate();
            BringStacksForward();
        }
        public void FlushNote(Note n) { NoteWindow w; if (Windows.TryGetValue(n.Id, out w) || hiddenWindows.TryGetValue(n.Id, out w)) w.Flush(); if (manager != null) manager.FlushPending(n); }
        public void FlushAll() { foreach (var w in Windows.Values.ToArray()) w.Flush(); foreach (var w in hiddenWindows.Values.ToArray()) w.Flush(); if (manager != null) manager.FlushPending(); }
        public void Manage() { if (manager == null) { manager = new ManagerWindow(this); manager.Closed += (s, e) => manager = null; } manager.Show(); Native.ActivateWindow(manager); }
        public void ToggleManage()
        {
            if (manager != null && manager.IsVisible && manager.IsActive) { manager.Close(); return; }
            Manage();
        }
        public void Settings()
        {
            if (settingsWindow == null)
            {
                settingsWindow = new SettingsWindow(this);
                settingsWindow.Closed += (s, e) => settingsWindow = null;
                settingsWindow.Show();
            }
            else
            {
                if (settingsWindow.WindowState == WindowState.Minimized) settingsWindow.WindowState = WindowState.Normal;
                settingsWindow.Activate();
            }
        }
        public void ValidateDataDirectory(string target)
        {
            if (string.IsNullOrWhiteSpace(target)) throw new ArgumentException(Ui.Text("请选择数据目录。"));
            var full = Path.GetFullPath(target); var current = DataDirectory;
            if (DataLocation.Same(full, current)) return;
            if (File.Exists(full)) throw new ArgumentException(Ui.Text("数据目录不能是文件。"));
            if (full.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar).StartsWith(current.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar) + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
                throw new ArgumentException(Ui.Text("不能把数据目录设置到当前数据目录的子目录。"));
            var targetDatabase = Path.Combine(full, "deskpins.db");
            if (File.Exists(targetDatabase)) ValidateDatabase(targetDatabase);
        }
        private static void ValidateDatabase(string file)
        {
            using (var db = new Sqlite(file, true))
            {
                var check = db.Query("PRAGMA quick_check;");
                if (check.Count != 1 || (string)check[0][0] != "ok") throw new IOException(Ui.Text("备份已损坏。"));
                if (Convert.ToInt32(db.Query("PRAGMA user_version;")[0][0]) > 1) throw new IOException(Ui.Text("数据库由更新版本创建，请升级 DeskPins。"));
                var ids = new HashSet<string>(StringComparer.Ordinal);
                foreach (var row in db.Query("SELECT id,metadata FROM notes;"))
                {
                    var note = Json.Read<Note>((string)row[1]);
                    if (note == null || string.IsNullOrWhiteSpace(note.Id) || !string.Equals(note.Id, row[0] as string, StringComparison.Ordinal) || !ids.Add(note.Id)) throw new IOException(Ui.Text("便签元数据无效。"));
                }
                var rows = db.Query("SELECT payload FROM catalog WHERE id=1;");
                if (rows.Count > 0) { var catalog = Json.Read<Catalog>((string)rows[0][0]); if (catalog == null) throw new IOException(Ui.Text("数据库目录信息无效。")); catalog.Normalize(); }
            }
        }
        public void ApplyDataDirectory(string target, string pointerFile = null)
        {
            ValidateDataDirectory(target);
            var full = Path.GetFullPath(target);
            if (DataLocation.Same(full, DataDirectory)) { DataLocation.SetCustom(full, pointerFile); return; }
            Directory.CreateDirectory(full);
            var targetDatabase = Path.Combine(full, "deskpins.db");
            if (!File.Exists(targetDatabase)) { FlushAll(); Library.Repository.Backup(targetDatabase); }
            DataLocation.SetCustom(full, pointerFile);
        }
        public void Collections(string type) { new CollectionsWindow(this, type).ShowDialog(); }
        public void Tags(Note n) { AssignTags(Targets(n).ToArray()); }
        public void AssignTags(Note[] notes)
        {
            if (notes.Length == 0) return; var window = new Window { Title = Ui.Text("设置标签"), Width = 380, Height = 420, WindowStartupLocation = WindowStartupLocation.CenterScreen, ShowInTaskbar = false }; var panel = new DockPanel { Margin = new Thickness(12) }; var buttons = new WrapPanel(); DockPanel.SetDock(buttons, Dock.Bottom); panel.Children.Add(buttons); var list = new StackPanel(); panel.Children.Add(new ScrollViewer { Content = list }); var checks = new Dictionary<string, CheckBox>(); Action refresh = () => { list.Children.Clear(); checks.Clear(); foreach (var t in Library.Catalog.Tags) { var c = new CheckBox { Content = t.Name, IsChecked = notes.All(n => n.Tags.Contains(t.Id)), Foreground = Ui.Brush(t.Color), Margin = new Thickness(4, 7, 4, 7) }; checks[t.Id] = c; list.Children.Add(c); } };
            Action<bool> apply = replace => { foreach (var n in notes) { if (replace) n.Tags.Clear(); foreach (var pair in checks.Where(p => p.Value.IsChecked == true)) if (!n.Tags.Contains(pair.Key)) n.Tags.Add(pair.Key); Library.Save(n); } window.Close(); }; buttons.Children.Add(Ui.Button("新增标签", () => { Collections("tags"); refresh(); })); buttons.Children.Add(Ui.Button("添加", () => apply(false))); buttons.Children.Add(Ui.Button("替换", () => apply(true))); buttons.Children.Add(Ui.Button("清空", () => { foreach (var n in notes) { n.Tags.Clear(); Library.Save(n); } window.Close(); })); refresh(); window.Content = panel; window.ShowDialog();
        }
        public void NewStack(Note n) { var name = Ui.Ask("新建堆叠", "名称", Ui.Text("新堆叠")); if (name == null) return; var stack = new NoteStack { Name = name, Color = NoteStack.AutoColor(Library.Catalog.Stacks) }; Library.Catalog.Stacks.Add(stack); Library.SaveCatalog(); SetNoteStack(n, stack.Id); }
        public string FolderPath(Folder f) { var result = f.Name; var visited = new HashSet<string> { f.Id }; while (f.ParentId != "") { f = Library.Catalog.Folders.FirstOrDefault(x => x.Id == f.ParentId); if (f == null || !visited.Add(f.Id)) break; result = f.Name + " / " + result; } return result; }
        public void EnsureUnlocked(Folder f) { if (f.Encrypted && Library.SessionPassword == null) Unlock(); if (f.Encrypted && Library.SessionPassword == null) throw new OperationCanceledException("未解锁加密存储。"); }
        public void Unlock() { var password = Ui.Ask("解锁加密存储", Library.Catalog.Settings.PasswordVerifier == "" ? "设置密码（请妥善保管）" : "输入密码", "", true); if (password != null) Library.Unlock(password); }
        public void Paste(NoteWindow w)
        {
            if (w.Note.Locked) return;
            if (Clipboard.ContainsImage()) { var image = Clipboard.GetImage(); if (w.ImageEditor != null) w.ImageEditor.Replace(image); else if (string.IsNullOrWhiteSpace(new TextRange(w.TextEditor.Document.ContentStart, w.TextEditor.Document.ContentEnd).Text)) { w.Note.Kind = NoteKind.Image; var editor = new ImageEditor { MaxUndo = Library.Catalog.Settings.ImageUndoLevels, SaveFormat = Library.Catalog.Settings.ImageSaveType }; editor.Read(new byte[0]); editor.Replace(image); w.Note.Body = editor.Bytes(); Library.Save(w.Note); w.ReloadContent(); } else w.TextEditor.InsertImage(image); }
            else if (w.TextEditor != null) w.TextEditor.Paste(); w.QueueSave();
        }
        public bool IsImage(string path) { return new[] { ".png", ".jpg", ".jpeg", ".gif", ".bmp", ".tif", ".tiff" }.Contains(Path.GetExtension(path).ToLowerInvariant()); }
        public void LoadImage(Note n, string file) { var bytes = File.ReadAllBytes(file); if (bytes.Length > Transfer.MaxPacket) throw new IOException("图片文件过大。"); var editor = new ImageEditor { MaxUndo = Library.Catalog.Settings.ImageUndoLevels, SaveFormat = Library.Catalog.Settings.ImageSaveType }; editor.Read(bytes); n.Kind = NoteKind.Image; n.Body = editor.Bytes(); n.PlainText = ""; Library.Save(n); }
        public void Export(Note n)
        {
            Library.Load(n); var file = Ui.SaveFile("DeskPins 便签|*.dpn|Stickies 传输文本|*.sti|Markdown|*.md|RTF|*.rtf|纯文本|*.txt|PNG 图片|*.png", n.DisplayTitle.Replace('/', '_').Replace('\\', '_')); if (file == null) return; ExportTo(n, file);
        }
        public void ExportTo(Note n, string file) { FlushNote(n); Library.Load(n); var extension = Path.GetExtension(file).ToLowerInvariant(); byte[] bytes; if (extension == ".dpn") bytes = Json.Bytes(NotePackage.From(n)); else if (extension == ".sti") bytes = new UTF8Encoding(false).GetBytes(Transfer.EncodeSticky(n)); else if (extension == ".md" && n.Kind == NoteKind.Text) { var editor = new TextEditor(); editor.Read(n); bytes = new UTF8Encoding(false).GetBytes(MarkdownExporter.ToMarkdown(editor.Document, n.FontSize)); } else if (extension == ".txt") bytes = new UTF8Encoding(false).GetBytes(n.PlainText ?? ""); else if (extension == ".rtf" && n.Kind == NoteKind.Text) bytes = n.Body; else if (extension == ".png" && n.Kind == NoteKind.Image) bytes = n.Body; else throw new InvalidDataException("内容类型与导出格式不匹配。"); AtomicFile.Write(file, bytes); }
        public void Capture() { var capture = new CaptureWindow(Library.Catalog.Settings.ScreenGrabUi); capture.ShowDialog(); if (capture.Result == null) return; var n = Library.Create(NoteKind.Image); var editor = new ImageEditor { MaxUndo = Library.Catalog.Settings.ImageUndoLevels, SaveFormat = Library.Catalog.Settings.ImageSaveType }; editor.Read(new byte[0]); editor.Replace(capture.Result); n.Body = editor.Bytes(); Library.Save(n); Focus(n); }
        public void AddTrayMenu(string label, Action action) { if (tray == null) return; var item = tray.ContextMenuStrip.Items.Add(label); item.Click += (s, e) => action(); }
        public void Import(string file)
        {
            Note n; string ext = Path.GetExtension(file).ToLowerInvariant(); if (ext == ".dpn") n = Json.Read<NotePackage>(File.ReadAllBytes(file)).Import(); else if (ext == ".sti") n = Transfer.DecodeSticky(File.ReadAllText(file)); else if (ext == ".md") { n = new Note { Body = new byte[0], PlainText = "" }; var defaultFont = Library.Catalog.Settings.DefaultFontName; var defaultSize = Library.Catalog.Settings.DefaultFontSize; n.FontName = defaultFont; n.FontSize = defaultSize; var text = new TextEditor(); text.Document = MarkdownRenderer.ToFlowDocument(File.ReadAllText(file), defaultSize, new FontFamily(defaultFont)); text.Write(n); n.Title = Path.GetFileNameWithoutExtension(file); } else { n = new Note { Body = new byte[0], PlainText = "" }; if (IsImage(file)) { n.Kind = NoteKind.Image; var img = new ImageEditor { MaxUndo = Library.Catalog.Settings.ImageUndoLevels, SaveFormat = Library.Catalog.Settings.ImageSaveType }; img.Read(File.ReadAllBytes(file)); n.Body = img.Bytes(); } else if (ext == ".rtf") { n.Body = File.ReadAllBytes(file); var e = new TextEditor(); e.Read(n); e.Write(n); } else n.PlainText = File.ReadAllText(file); n.Title = Path.GetFileNameWithoutExtension(file); }
            Library.Add(n); Focus(n);
        }
        public void TransferFile(Note n, bool move)
        {
            string file = Library.Catalog.Settings.TransferFile; if (string.IsNullOrWhiteSpace(file)) { file = Ui.SaveFile("DeskPins 传输文件|*.dpx", "transfer.dpx"); if (file == null) return; Library.Catalog.Settings.TransferFile = file; Library.SaveCatalog(); }
            Library.Load(n);
            using (var transferLock = new FileStream(file + ".lock", FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None)) { byte[] data = File.Exists(file) ? File.ReadAllBytes(file) : new byte[0]; var notes = data.Length == 0 ? new List<NotePackage>() : Json.Read<List<NotePackage>>(data); notes.Add(NotePackage.From(n)); AtomicFile.Write(file, Json.Bytes(notes)); }
            if (move) Library.Move(n, NoteState.Closed);
        }
        public void ImportTransfer()
        {
            string file = Library.Catalog.Settings.TransferFile; if (!File.Exists(file)) throw new FileNotFoundException("传输文件不存在。");
            using (var transferLock = new FileStream(file + ".lock", FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None))
            {
                var data = File.ReadAllBytes(file); if (data.Length == 0) return; var packages = Json.Read<List<NotePackage>>(data); var notes = packages.Select(p => p.Import()).ToArray();
                FlushAll(); Library.Atomic(() => { for (int i = 0; i < packages.Count; i++) { string id = packages[i].PackageId; if (string.IsNullOrEmpty(id)) { using (var hash = SHA256.Create()) id = BitConverter.ToString(hash.ComputeHash(Json.Bytes(packages[i]))) + ":" + i; } if (Library.Repository.ReceiveOnce(id)) Library.Add(notes[i]); } });
                AtomicFile.Write(file, new byte[0]);
            }
            Sync();
        }
        public void ImportStickies() { var file = Ui.OpenFile("Stickies v10 数据库|*.db"); if (file == null) return; var result = StickiesImporter.Read(file); FlushAll(); Library.Atomic(() => { Library.Catalog.Folders.AddRange(result.Catalog.Folders); Library.Catalog.Stacks.AddRange(result.Catalog.Stacks); foreach (var n in result.Notes) { if (n.Kind == NoteKind.Text) { var editor = new TextEditor(); editor.Read(n); editor.Write(n); } Library.Add(n); } Library.SaveCatalog(); }); UpdateAttachments(); Sync(); MessageBox.Show(string.Format(Ui.Text("导入 {0} 张便签。"), result.Notes.Count) + (result.EncryptedSkipped > 0 ? " " + string.Format(Ui.Text("原版加密便签 {0} 张未导入，请在原版解密后再导入。"), result.EncryptedSkipped) : ""), "DeskPins"); }
        public void Backup() { FlushAll(); var file = Ui.SaveFile("DeskPins 数据库备份|*.dpbackup", "DeskPins-" + DateTime.Now.ToString("yyyyMMdd-HHmmss") + ".dpbackup"); if (file != null) Library.Repository.Backup(file); }
        public bool Restore(bool merge)
        {
            var file = Ui.OpenFile("DeskPins 数据库 / 备份|*.dpbackup;*.db");
            return file != null && RestoreBackup(file, merge);
        }
        public bool RestoreBackup(string file, bool merge, string[] selectedIds = null, Window owner = null)
        {
            ValidateDatabase(file);
            string[] ids;
            using (var source = new Sqlite(file, true)) ids = source.Query("SELECT id FROM notes;").Select(r => (string)r[0]).Where(id => selectedIds == null || selectedIds.Contains(id)).ToArray();
            if (selectedIds != null && ids.Length == 0) return false;
            var overwritten = ids.Count(id => Library.Notes.ContainsKey(id));
            var message = string.Format(Ui.Text("将恢复 {0} 张便签，其中 {1} 张会覆盖当前版本。执行前将自动备份当前数据。"), ids.Length, overwritten);
            if (!merge) message += "\n" + Ui.Text("完整恢复会替换当前全部便签和设置。此操作不受设置窗口的取消按钮影响。");
            if (!Ui.Confirm(message, owner)) return false;
            RestoreBackupData(file, merge, selectedIds);
            return true;
        }
        public string RestoreBackupData(string file, bool merge, string[] selectedIds = null)
        {
            ValidateDatabase(file);
            FlushAll();
            var backup = Path.Combine(DataDirectory, "before-restore-" + DateTime.Now.ToString("yyyyMMdd-HHmmss-fff") + "-" + Guid.NewGuid().ToString("N") + ".db");
            Library.Repository.Backup(backup);
            Library.Repository.ImportBackup(file, merge, selectedIds);
            try { Library.Reload(); }
            catch (Exception ex)
            {
                storageFailed = true; Exiting = true;
                if (timer != null) timer.Change(Timeout.Infinite, Timeout.Infinite);
                Library.Repository.Dispose();
                throw new IOException(Ui.Text("恢复已提交，但数据重载失败。已停止数据库访问以防止旧数据回写，请关闭并重新启动 DeskPins；恢复前备份保留在数据目录。"), ex);
            }
            try
            {
                foreach (var w in Windows.Values.ToArray()) w.CloseInternal(false);
                foreach (var w in hiddenWindows.Values.ToArray()) w.CloseInternal(false);
                Windows.Clear(); hiddenWindows.Clear(); UpdateAttachments(); Sync();
                var errors = ApplySettingsReport();
                if (errors.Count > 0) Ui.Error(new InvalidOperationException(Ui.Text("恢复已完成，但部分功能应用失败：") + "\n" + string.Join("\n", errors)));
            }
            catch (Exception ex) { Ui.Error(new InvalidOperationException(Ui.Text("恢复已完成，但部分功能应用失败：") + "\n" + ex.Message)); }
            return backup;
        }
        public void Print(NoteWindow w) { w.Flush(); var d = new PrintDialog(); if (d.ShowDialog() != true) return; if (w.TextEditor != null) { var clone = new FlowDocument(); var range = new TextRange(clone.ContentStart, clone.ContentEnd); using (var stream = new MemoryStream(w.Note.Body)) range.Load(stream, DataFormats.Rtf); clone.PageWidth = d.PrintableAreaWidth; clone.PageHeight = d.PrintableAreaHeight; clone.PagePadding = new Thickness(30); d.PrintDocument(((IDocumentPaginatorSource)clone).DocumentPaginator, "DeskPins"); } else d.PrintVisual(w.ImageEditor, Ui.Text("DeskPins 图片便签")); }
        public async void Send(Note n, string address, string email)
        {
            try { Library.Load(n); if (!string.IsNullOrWhiteSpace(address)) { if (!Library.Catalog.Settings.Networking) throw new InvalidOperationException("请在设置中启用网络功能。"); await Transfer.SendAsync(n, address, Library.Catalog.Settings.NetworkPort); } else if (!string.IsNullOrWhiteSpace(email)) { if (Library.Catalog.Settings.EmailViaClient) { ComposeMail(n, email); Log("已打开邮件草稿。"); return; } await SendMail(n, email); } else throw new InvalidOperationException("收件人没有地址。"); Log("便签发送成功。"); } catch (Exception ex) { Ui.Error(ex); }
        }
        public void SendCustom(Note n) { var address = Ui.Ask("发送便签", "多个地址用分号分隔（主机:端口或邮箱）"); if (address == null) return; foreach (var item in address.Split(';').Where(s => !string.IsNullOrWhiteSpace(s))) { var target = item.Trim(); Send(n, target.Contains("@") ? "" : target, target.Contains("@") ? target : ""); } }
        private async Task SendMail(Note n, string destination)
        {
            var s = Library.Catalog.Settings; if (!s.EmailEnabled) throw new InvalidOperationException("请在设置中启用 SMTP 发送。");
            using (var message = new MailMessage(s.SmtpFrom, destination) { Subject = n.DisplayTitle, Body = n.PlainText ?? "图片便签", BodyEncoding = Encoding.UTF8, SubjectEncoding = Encoding.UTF8 }) using (var smtp = new SmtpClient(s.SmtpHost, s.SmtpPort) { EnableSsl = s.SmtpSsl })
            { if (s.SmtpUser != "") smtp.Credentials = new NetworkCredential(s.SmtpUser, UnprotectSecret(s.SmtpSecret)); if (n.Body != null && n.Body.Length > 0) message.Attachments.Add(new System.Net.Mail.Attachment(new MemoryStream(n.Body), n.Kind == NoteKind.Image ? "note.png" : "note.rtf")); await smtp.SendMailAsync(message); }
        }
        public void ComposeMail(Note n, string destination) { FlushNote(n); Library.Load(n); var address = new MailAddress(destination).Address; var body = n.PlainText ?? ""; if (body.Length > 30000) throw new InvalidOperationException("邮件客户端草稿正文过长，请使用 SMTP 附件发送。"); var uri = "mailto:" + Uri.EscapeDataString(address) + "?subject=" + Uri.EscapeDataString(n.DisplayTitle) + "&body=" + Uri.EscapeDataString(body); Process.Start(new ProcessStartInfo(uri) { UseShellExecute = true }); }
        public string ProtectSecret(string secret) { return Convert.ToBase64String(ProtectedData.Protect(Encoding.UTF8.GetBytes(secret), null, DataProtectionScope.CurrentUser)); }
        private string UnprotectSecret(string secret) { return string.IsNullOrEmpty(secret) ? "" : Encoding.UTF8.GetString(ProtectedData.Unprotect(Convert.FromBase64String(secret), null, DataProtectionScope.CurrentUser)); }
        public void PlayAlarm() { StopSound(); if (!Library.Catalog.Settings.AlarmSoundEnabled) return; var path = Library.Catalog.Settings.AlarmSound; if (File.Exists(path)) { sound = new SoundPlayer(path); try { if (Library.Catalog.Settings.AlarmLoop) sound.PlayLooping(); else sound.Play(); } catch (Exception ex) { Log(ex.Message); } } else SystemSounds.Exclamation.Play(); }
        public void StopSound() { if (sound != null) { sound.Stop(); sound.Dispose(); sound = null; } }
        public void PlayWakeSound() { var path = Library.Catalog.Settings.WakeSound; if (File.Exists(path)) Task.Run(() => { try { using (var wake = new SoundPlayer(path)) wake.PlaySync(); } catch (Exception ex) { Log(ex.Message); } }); else if (!testMode) SystemSounds.Asterisk.Play(); }
        public bool IsAttachmentVisible(Note n) { return n.Attachment != null && attachedVisible.Contains(n.Id); }
        public void OpenLog() { var file = Path.Combine(Path.GetDirectoryName(Library.Repository.FilePath), "deskpins.log"); if (!File.Exists(file)) AtomicFile.Write(file, new byte[0]); Process.Start(new ProcessStartInfo(file) { UseShellExecute = true }); }
        public void EditSource(Note n) { var source = Ui.Ask("编辑发送者", "地址", n.Source); if (source != null) { n.Source = source; Library.Save(n); } }
        public void Reply(Note n, bool secret) { FlushNote(n); Library.Load(n); if (string.IsNullOrWhiteSpace(n.Source)) throw new InvalidOperationException("这张便签没有发送者。"); var copy = n.Clone(); copy.Secret = secret || n.Secret; Send(copy, n.Source.Contains(":") || n.SourcePort == 0 || n.SourcePort == 52673 ? n.Source : n.Source + ":" + n.SourcePort, ""); }
        private void Schedule()
        {
            if (disposed || testMode) return; var due = Library.NextDue(); long delay = due.HasValue ? Math.Max(50, (long)(due.Value - DateTime.UtcNow).TotalMilliseconds) : int.MaxValue; delay = Math.Min(int.MaxValue, delay); if (Library.Catalog.Settings.BackupHours > 0) delay = Math.Min(delay, Math.Max(1000, (long)(Library.Catalog.Settings.LastBackupUtc.AddHours(Library.Catalog.Settings.BackupHours) - DateTime.UtcNow).TotalMilliseconds));
            if (timer == null) timer = new Timer(o => Application.Current.Dispatcher.BeginInvoke(new Action(Tick))); timer.Change((int)delay, Timeout.Infinite);
        }
        private void Tick() { if (disposed) return; try { Library.Tick(DateTime.UtcNow); var s = Library.Catalog.Settings; if (s.BackupHours > 0 && DateTime.UtcNow - s.LastBackupUtc > TimeSpan.FromHours(s.BackupHours)) { FlushAll(); string dir = Path.Combine(Path.GetDirectoryName(Library.Repository.FilePath), "backups"); Directory.CreateDirectory(dir); Library.Repository.Backup(Path.Combine(dir, "DeskPins-" + DateTime.Now.ToString("yyyyMMdd-HHmmss") + ".db")); s.LastBackupUtc = DateTime.UtcNow; Library.SaveCatalog(); if (s.BackupRetentionDays > 0) PruneAutomaticBackups(dir, s.BackupRetentionDays, DateTime.UtcNow); } if (s.ClosedRetentionDays > 0) foreach (var n in Library.Notes.Values.Where(n => n.State == NoteState.Closed && DateTime.UtcNow - n.StateUtc > TimeSpan.FromDays(s.ClosedRetentionDays)).ToArray()) Library.Delete(n); Schedule(); } catch (Exception ex) { Log(ex.Message); } }
        public static int PruneAutomaticBackups(string directory, int retentionDays, DateTime utcNow)
        {
            if (retentionDays <= 0 || string.IsNullOrWhiteSpace(directory) || !Directory.Exists(directory)) return 0;
            var cutoff = utcNow.AddDays(-retentionDays);
            int removed = 0;
            foreach (var file in Directory.EnumerateFiles(directory, "DeskPins-*.db"))
            {
                string stem = Path.GetFileNameWithoutExtension(file);
                if (stem.Length != 24 || !stem.StartsWith("DeskPins-", StringComparison.OrdinalIgnoreCase) || stem[17] != '-') continue;
                DateTime stamp;
                if (!DateTime.TryParseExact(stem.Substring(9), "yyyyMMdd-HHmmss", System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.None, out stamp)) continue;
                try
                {
                    if (File.GetLastWriteTimeUtc(file) < cutoff) { File.Delete(file); removed++; }
                }
                catch (IOException) { } catch (UnauthorizedAccessException) { }
            }
            return removed;
        }
        private void PowerChanged(object sender, Microsoft.Win32.PowerModeChangedEventArgs e) { if (e.Mode == Microsoft.Win32.PowerModes.Resume) Application.Current.Dispatcher.BeginInvoke(new Action(Tick)); }
        public static List<string> ApplySteps(IEnumerable<KeyValuePair<string, Action>> steps)
        {
            var errors = new List<string>();
            foreach (var step in steps) { try { step.Value(); } catch (Exception ex) { errors.Add(Ui.Text(step.Key) + ": " + ex.Message); } }
            return errors;
        }
        public void ApplySettings()
        {
            var errors = ApplySettingsReport();
            if (errors.Count > 0) Ui.Error(new InvalidOperationException(string.Join("\n", errors)));
        }
        public List<string> ApplySettingsReport()
        {
            var errors = new List<string>();
            if (testMode) return errors;
            var s = Library.Catalog.Settings;
            bool languageChanged = !string.Equals(appliedLanguage, s.Language ?? "", StringComparison.OrdinalIgnoreCase);
            bool languageLoaded = false;
            try { Ui.LoadLanguage(s.Language); languageLoaded = true; } catch (Exception ex) { errors.Add(Ui.Text("语言") + ": " + ex.Message); }
            Native.UnregisterHotKey(source.Handle, 1); Native.UnregisterHotKey(source.Handle, 2); Native.UnregisterHotKey(source.Handle, 3);
            var keys = new[] { s.GlobalNewKey, s.GlobalToggleKey, s.GlobalManageKey };
            var names = new[] { "新建便签", "显示 / 隐藏便签", "管理便签…" };
            errors.AddRange(ApplySteps(keys.Select((key, index) => new KeyValuePair<string, Action>(names[index], () =>
            {
                if (!Native.RegisterHotkey(source.Handle, index + 1, key)) throw new InvalidOperationException(Ui.Text("全局快捷键被其他应用占用，请在设置中修改。"));
            }))));
            if (listener != null) { listener.Stop(); listener = null; }
            if (s.Networking)
            {
                try { listener = new TcpListener(IPAddress.Any, s.NetworkPort); listener.Start(); var current = listener; Task.Run(() => ReceiveLoop(current)); }
                catch (Exception ex) { if (listener != null) listener.Stop(); listener = null; errors.Add(Ui.Text("网络") + ": " + ex.Message); }
            }
            try
            {
                if (winHook != IntPtr.Zero) { Native.UnhookWinEvent(winHook); winHook = IntPtr.Zero; }
                if (foregroundHook != IntPtr.Zero) { Native.UnhookWinEvent(foregroundHook); foregroundHook = IntPtr.Zero; }
                if (Library.Notes.Values.Any(n => n.Attachment != null)) EnsureAttachmentHook();
                if (languageChanged && languageLoaded) { RefreshLanguageSurfaces(); appliedLanguage = Ui.CurrentLanguage; }
                else { foreach (var w in Windows.Values) w.RefreshAppearance(); foreach (var w in hiddenWindows.Values) w.RefreshAppearance(); if (stackDock != null) stackDock.Refresh(); if (manager != null) manager.RefreshEditorSettings(); }
            }
            catch (Exception ex) { errors.Add(Ui.Text("界面与附着") + ": " + ex.Message); }
            return errors;
        }
        private void RefreshLanguageSurfaces()
        {
            FlushAll();
            var managerWasOpen = manager != null;
            if (managerWasOpen) { var oldManager = manager; manager = null; oldManager.Close(); }
            if (stackDock != null) { stackDock.Close(); stackDock = null; }
            RebuildTray();
            foreach (var w in Windows.Values) w.RefreshAppearance();
            foreach (var w in hiddenWindows.Values) w.RefreshAppearance();
            if (managerWasOpen) Manage();
            Sync();
        }
        private void RebuildTray() { if (tray == null) return; tray.Visible = false; tray.Dispose(); tray = null; BuildTray(); }
        public void SetAutoStart(bool enabled) { string startup = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Startup), "DeskPins.lnk"); if (enabled) { Type type = Type.GetTypeFromProgID("WScript.Shell"); dynamic shell = Activator.CreateInstance(type); dynamic shortcut = shell.CreateShortcut(startup); shortcut.TargetPath = Process.GetCurrentProcess().MainModule.FileName; shortcut.WorkingDirectory = AppDomain.CurrentDomain.BaseDirectory; shortcut.Save(); } else if (File.Exists(startup)) File.Delete(startup); }
        public void ValidateSettings(Settings s)
        {
            if (s.NetworkPort < 1 || s.NetworkPort > 65535 || s.SmtpPort < 1 || s.SmtpPort > 65535) throw new ArgumentException(Ui.Text("端口需在 1–65535 范围内。"));
            if (s.TomorrowHour < 0 || s.TomorrowHour > 23 || s.SnoozeMinutes < 1) throw new ArgumentException(Ui.Text("明天唤醒小时需为 0–23，稍后提醒分钟数需大于零。"));
            if (string.IsNullOrWhiteSpace(s.DefaultFontName)) throw new ArgumentException(Ui.Text("字体名称不能为空。"));
            if (s.BackupRetentionDays < 0) throw new ArgumentException(Ui.Text("自动备份保留天数不能小于零。"));
            if (s.CustomLinkSchemes != null && s.CustomLinkSchemes.Any(scheme => !LinkPolicy.IsValidScheme(LinkPolicy.NormalizeScheme(scheme)))) throw new ArgumentException(Ui.Text("链接协议格式无效。"));
            if (double.IsNaN(s.DefaultFontSize) || double.IsInfinity(s.DefaultFontSize) || s.DefaultFontSize < 1 || s.DefaultFontSize > 200 || s.DefaultFontSize != Math.Round(s.DefaultFontSize)) throw new ArgumentException(Ui.Text("默认字号需为 1–200 px 之间的整数。"));
            if (double.IsNaN(s.ZoomMinFontSize) || double.IsNaN(s.ZoomMaxFontSize) || double.IsInfinity(s.ZoomMinFontSize) || double.IsInfinity(s.ZoomMaxFontSize) || s.ZoomMinFontSize < 1 || s.ZoomMaxFontSize > 200 || s.ZoomMinFontSize > s.ZoomMaxFontSize || s.ZoomMinFontSize != Math.Round(s.ZoomMinFontSize) || s.ZoomMaxFontSize != Math.Round(s.ZoomMaxFontSize)) throw new ArgumentException(Ui.Text("滚轮缩放字号需在 1–200 px 之间，且最小字号不能大于最大字号。"));
            var gestures = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var action in DefaultShortcuts.Keys) { string custom; string key = s.Shortcuts.TryGetValue(action, out custom) ? custom : DefaultShortcuts[action]; if (string.IsNullOrWhiteSpace(key)) continue; Key parsedKey; ModifierKeys parsedMods; if (!Ui.TryParseGesture(key, out parsedKey, out parsedMods)) throw new ArgumentException(Ui.Text("快捷键格式无效。") + key); var signature = parsedKey + ":" + parsedMods; if (!gestures.Add(signature)) throw new ArgumentException(Ui.Text("便签快捷键重复：") + key); }
            gestures.Clear(); foreach (var key in new[] { s.GlobalNewKey, s.GlobalToggleKey, s.GlobalManageKey }.Where(k => !string.IsNullOrWhiteSpace(k))) { Key parsedKey; ModifierKeys parsedMods; if (!Ui.TryParseGesture(key, out parsedKey, out parsedMods)) throw new ArgumentException(Ui.Text("快捷键格式无效。") + key); if (parsedMods == ModifierKeys.None && !(parsedKey >= Key.F1 && parsedKey <= Key.F24)) throw new ArgumentException(Ui.Text("全局快捷键必须包含修饰键或功能键。")); var signature = parsedKey + ":" + parsedMods; if (!gestures.Add(signature)) throw new ArgumentException(Ui.Text("全局快捷键不能重复。")); }
            Ui.ValidateLanguage(s.Language);
            foreach (var style in s.Styles) { System.Windows.Media.ColorConverter.ConvertFromString(style.Color); System.Windows.Media.ColorConverter.ConvertFromString(style.Foreground); if (string.IsNullOrWhiteSpace(style.FontName)) throw new ArgumentException(Ui.Text("字体名称不能为空。")); }
            if (s.SkinPath != "") ValidateSkin(s.SkinPath);
        }
        public string ShortcutFor(string action) { string custom; return Library.Catalog.Settings.Shortcuts.TryGetValue(action, out custom) ? custom : DefaultShortcuts[action]; }
        public string ActionFor(Key key, ModifierKeys mods) { foreach (var pair in DefaultShortcuts) { string text = ShortcutFor(pair.Key); if (string.IsNullOrWhiteSpace(text)) continue; Key parsedKey; ModifierKeys parsedMods; if (Ui.TryParseGesture(text, out parsedKey, out parsedMods) && parsedKey == key && parsedMods == mods) return pair.Key; } if (key == Key.F2 && mods == ModifierKeys.None && !string.IsNullOrWhiteSpace(ShortcutFor("title"))) return "title"; return null; }
        public void UpdateAttachments()
        {
            if (disposed) return;
            var attached = Library.Notes.Values.Where(n => n.Attachment != null && n.State == NoteState.Desktop).ToArray();
            var foreground = Native.ForegroundWindowHandle;
            if (foreground != IntPtr.Zero && !OwnsWindow(foreground)) lastExternalForeground = foreground;
            UpdateAttachmentVisibility(Native.Windows(), lastExternalForeground);
            if (attached.Length > 0 && !testMode) EnsureAttachmentHook();
            Sync();
        }
        private void UpdateAttachmentVisibility(IEnumerable<WindowInfo> windows, IntPtr activeHandle)
        {
            var attached = Library.Notes.Values.Where(n => n.Attachment != null && n.State == NoteState.Desktop).ToArray();
            attachedVisible.Clear();
            if (activeHandle == IntPtr.Zero || attached.Length == 0) return;
            var window = windows.FirstOrDefault(w => w.Handle == activeHandle && !OwnsWindow(w.Handle));
            if (window == null) return;
            foreach (var n in attached)
            {
                if (!WindowMatch.Wildcard(window.Title, n.Attachment.TitlePattern) || !WindowMatch.Wildcard(window.Class, n.Attachment.ClassPattern)) continue;
                attachedVisible.Add(n.Id);
                if (n.Attachment.Relative)
                {
                    n.Left = window.Bounds.Left + n.Attachment.OffsetX;
                    n.Top = window.Bounds.Top + n.Attachment.OffsetY;
                    ReloadPosition(n);
                }
            }
        }
        private void QueueAttachmentUpdate() { Application.Current.Dispatcher.BeginInvoke(new Action(() => { attachmentDebounce.Stop(); attachmentDebounce.Start(); })); }
        private void EnsureAttachmentHook()
        {
            if (winHook == IntPtr.Zero)
            {
                winEvent = (h, ev, w, obj, child, thread, time) => { if (obj != 0 || w == IntPtr.Zero || disposed || OwnsWindow(w)) return; QueueAttachmentUpdate(); };
                winHook = Native.SetWinEventHook(0x8000, 0x800B, IntPtr.Zero, winEvent, 0, 0, 2);
            }
            if (foregroundHook == IntPtr.Zero)
            {
                foregroundEvent = (h, ev, w, obj, child, thread, time) =>
                {
                    if (disposed) return;
                    var fg = w != IntPtr.Zero ? w : Native.ForegroundWindowHandle;
                    if (fg != IntPtr.Zero && !OwnsWindow(fg)) lastExternalForeground = fg;
                    QueueAttachmentUpdate();
                };
                foregroundHook = Native.SetWinEventHook(0x0003, 0x0003, IntPtr.Zero, foregroundEvent, 0, 0, 2);
            }
        }
        public bool OwnsWindow(IntPtr h) { if (h == IntPtr.Zero) return false; if (Native.IsOwnProcessWindow(h)) return true; return h == source.Handle || Windows.Values.Any(w => new WindowInteropHelper(w).Handle == h) || hiddenWindows.Values.Any(w => new WindowInteropHelper(w).Handle == h) || (stackDock != null && new WindowInteropHelper(stackDock).Handle == h) || (manager != null && new WindowInteropHelper(manager).Handle == h) || (settingsWindow != null && new WindowInteropHelper(settingsWindow).Handle == h); }
        private async Task ReceiveLoop(TcpListener current)
        {
            while (!disposed && listener == current) { TcpClient client; try { client = await current.AcceptTcpClientAsync(); } catch (ObjectDisposedException) { break; } catch (SocketException) { break; } _ = Task.Run(() => { using (client) { try { client.ReceiveTimeout = 5000; var text = Transfer.ReadFrame(client.GetStream()); var n = Transfer.DecodeSticky(text); var sourceAddress = ((IPEndPoint)client.Client.RemoteEndPoint).Address; n.Source = sourceAddress.ToString(); if (Library.Catalog.Settings.UseDns) { try { n.Source = Dns.GetHostEntry(sourceAddress).HostName; } catch (SocketException) { } } Application.Current.Dispatcher.BeginInvoke(new Action(() => { Library.Add(n); BringForward(); })); } catch (Exception ex) { Log(ex.Message); } } }); }
        }
        public Skin GetSkin(string file) { if (string.IsNullOrWhiteSpace(file)) file = Library.Catalog.Settings.SkinPath; if (string.IsNullOrWhiteSpace(file)) return null; Skin skin; if (skins.TryGetValue(file, out skin)) return skin; try { skin = Json.Read<Skin>(File.ReadAllText(file)); skins[file] = skin; return skin; } catch (Exception ex) { Log(ex.Message); return null; } }
        public void ValidateSkin(string file) { var skin = Json.Read<Skin>(File.ReadAllText(file)); new BrushConverter().ConvertFromString(skin.TitleColor); new BrushConverter().ConvertFromString(skin.TitleTextColor); new BrushConverter().ConvertFromString(skin.BorderColor); skins[file] = skin; }
        public void AddExtensionMenus(ContextMenu menu, Note n) { Api.AddMenus(menu, n); }
        private static System.Drawing.Icon LoadIcon() { using (var stream = typeof(AppHost).Assembly.GetManifestResourceStream("DeskPins.Icon.ico")) return new System.Drawing.Icon(stream); }
        private void BuildTray()
        {
            tray = new System.Windows.Forms.NotifyIcon { Text = hidden ? "DeskPins · " + Ui.Text("便签已隐藏") : "DeskPins · " + Library.Notes.Count + " " + Ui.Text("张便签"), Icon = LoadIcon(), Visible = true }; tray.MouseClick += (s, e) => { if (e.Button == System.Windows.Forms.MouseButtons.Left) BringForward(); }; tray.MouseDoubleClick += (s, e) => { if (e.Button == System.Windows.Forms.MouseButtons.Left) New(); }; tray.ContextMenuStrip = BuildTrayMenu();
        }
        public System.Windows.Forms.ContextMenuStrip BuildTrayMenu()
        {
            var menu = new System.Windows.Forms.ContextMenuStrip { ShowItemToolTips = true };
            // 菜单项的 Click 发生在 WinForms 菜单的消息循环内；直接打开 WPF 模态窗口会和菜单循环互锁，
            // 表现为点击「从屏幕截取新建…」后整个应用卡住。先把动作排到菜单关闭后的 Dispatcher 队列。
            System.Windows.Forms.ToolStripMenuItem CreateItem(string text, Action action, string shortcut, string tooltip)
            {
                var item = new System.Windows.Forms.ToolStripMenuItem(Ui.Text(text)) { ShortcutKeyDisplayString = shortcut, ToolTipText = Ui.Text(tooltip) };
                item.Click += (s, e) =>
                {
                    Action invoke = () => { try { action(); } catch (Exception ex) { Ui.Error(ex); } };
                    try
                    {
                        var app = Application.Current;
                        if (app == null) invoke(); else app.Dispatcher.BeginInvoke(invoke, DispatcherPriority.Background);
                    }
                    catch (Exception ex) { Ui.Error(ex); }
                };
                return item;
            }
            menu.Items.Add(CreateItem("新建便签", () => New(), Library.Catalog.Settings.GlobalNewKey, "创建一张新便签"));
            var create = new System.Windows.Forms.ToolStripMenuItem(Ui.Text("新建")) { ToolTipText = Ui.Text("更多新建方式") };
            create.DropDownItems.Add(CreateItem("从剪贴板新建", () => New(null, true), "", "用剪贴板内容创建便签"));
            create.DropDownItems.Add(CreateItem("新建图片便签", () => New(NoteKind.Image), "", "创建空白图片便签"));
            create.DropDownItems.Add(CreateItem("从屏幕截取新建…", Capture, "", "框选屏幕区域并创建图片便签（Esc 取消）"));
            menu.Items.Add(create);
            menu.Items.Add(new System.Windows.Forms.ToolStripSeparator());
            menu.Items.Add(CreateItem("显示 / 隐藏全部便签", ToggleAll, Library.Catalog.Settings.GlobalToggleKey, "切换所有便签的显示状态"));
            menu.Items.Add(CreateItem("前置所有便签", BringForward, "", "把所有便签移到最前"));
            menu.Items.Add(CreateItem("管理便签…", Manage, Library.Catalog.Settings.GlobalManageKey, "打开 Manage notes"));
            menu.Items.Add(new System.Windows.Forms.ToolStripSeparator());
            menu.Items.Add(CreateItem("设置…", Settings, ShortcutFor("settings"), "打开应用设置"));
            menu.Items.Add(CreateItem("关于 DeskPins…", () => new AboutWindow().ShowDialog(), "", "查看版本与项目信息"));
            menu.Items.Add(new System.Windows.Forms.ToolStripSeparator());
            menu.Items.Add(CreateItem("退出", Exit, "", "保存并退出 DeskPins"));
            return menu;
        }
        public void Log(string message) { try { lock (logLock) File.AppendAllText(Path.Combine(Path.GetDirectoryName(Library.Repository.FilePath), "deskpins.log"), DateTime.UtcNow.ToString("o") + " " + message + Environment.NewLine); } catch (IOException) { } }
        private readonly object logLock = new object();
        public void Exit() { if (storageFailed) { Dispose(); Application.Current.Shutdown(); return; } if (Exiting) return; FlushAll(); Library.SaveCatalog(); Exiting = true; Dispose(); Application.Current.Shutdown(); }
        public void Dispose() { if (disposed) return; disposed = true; Exiting = true; if (timer != null) timer.Dispose(); attachmentDebounce.Stop(); if (winHook != IntPtr.Zero) Native.UnhookWinEvent(winHook); if (foregroundHook != IntPtr.Zero) Native.UnhookWinEvent(foregroundHook); Microsoft.Win32.SystemEvents.PowerModeChanged -= PowerChanged; if (listener != null) listener.Stop(); StopSound(); Api.Dispose(); if (manager != null) manager.Close(); if (settingsWindow != null) { settingsWindow.Close(); settingsWindow = null; } foreach (var w in Windows.Values.ToArray()) w.CloseInternal(!storageFailed); Windows.Clear(); foreach (var w in hiddenWindows.Values.ToArray()) w.CloseInternal(!storageFailed); hiddenWindows.Clear(); if (stackDock != null) { stackDock.Close(); stackDock = null; } Native.UnregisterHotKey(source.Handle, 1); Native.UnregisterHotKey(source.Handle, 2); Native.UnregisterHotKey(source.Handle, 3); source.Dispose(); if (tray != null) { tray.Visible = false; tray.Dispose(); } Library.Dispose(); }
    }
}
