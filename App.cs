// App.cs: the window
using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace H3ModLoader
{
    public class PackRow { public string Id { get; set; } public string Name { get; set; } public string Sub { get; set; } public Brush Tint { get; set; } }
    public class Row
    {
        public string Title { get; set; } public string Sub { get; set; } public string Note { get; set; } public Brush Tint { get; set; } public bool On { get; set; } public bool Enabled { get; set; } public double Fade { get { return On || CanSwitch != Visibility.Visible ? 1 : .55; } }
        public Visibility CanSwitch { get; set; } public Visibility CanRemove { get; set; } public object Entry; public string Do { get; set; } public string Act { get; set; }
        public Row() { Enabled = true; Note = ""; Sub = ""; CanRemove = Visibility.Collapsed; Do = "Remove"; Act = "remove"; }
    }
    public class Tile : INotifyPropertyChanged
    {
        public LibItem Item; bool on, asked; ImageSource pic; string sub; Brush tint; public string Title { get { return Item.Name; } } public string Tip { get; set; } public bool HasOld { get; set; }
        public bool On { get { return on; } set { if (on != value) { on = value; Tell("On"); } } } public string Sub { get { return sub; } set { if (sub != value) { sub = value; Tell("Sub"); } } } public Brush Tint { get { return tint; } set { if (tint != value) { tint = value; Tell("Tint"); } } }
        public string NoPic { get { return Item.Picture == null ? "No picture" : ""; } }
        public ImageSource Pic { get { if (!asked && Item.Picture != null) { asked = true; Load(); } return pic; } }
        async void Load() { var f = Item.Picture; try { pic = await Task.Run(() => { var b = new BitmapImage(); using (var s = new MemoryStream(File.ReadAllBytes(f))) { b.BeginInit(); b.CacheOption = BitmapCacheOption.OnLoad; b.DecodePixelWidth = 344; b.StreamSource = s; b.EndInit(); } b.Freeze(); return (ImageSource)b; }); Tell("Pic"); } catch { } }
        public event PropertyChangedEventHandler PropertyChanged; void Tell(string n) { var h = PropertyChanged; if (h != null) h(this, new PropertyChangedEventArgs(n)); }
    }
    public class Shelf : INotifyPropertyChanged
    {
        public string Title { get; set; } public List<Tile> Tiles { get; set; } public bool Full { get { return Tiles.All(t => t.On); } } public string Count { get { return Tiles.Count(t => t.On) + " of " + Tiles.Count; } } public string AllText { get { return Full ? "Choose none" : "Choose all"; } }
        public event PropertyChangedEventHandler PropertyChanged; public void Tell() { var h = PropertyChanged; if (h != null) h(this, new PropertyChangedEventArgs("")); }
    }

    public class Ui
    {
        public readonly Window W; public readonly Engine E; readonly Dispatcher D; string at; bool filling, busy, looking; TaskCompletionSource<bool> answer; System.Windows.Forms.NotifyIcon tray; bool quitting; List<OnHeadset> there; string thereNote = ""; string last = "";
        T F<T>(string n) where T : class { return (T)W.FindName(n); }
        Brush B(string n) { return (Brush)W.FindResource(n); }
        const string HeadsetId = "headset", LibId = "library", ToolsId = "tools", OfficialId = "official", OfficialName = "\"Official\" Unofficial Mods";

        public Ui(Engine e)
        {
            E = e; using (var s = Assembly.GetExecutingAssembly().GetManifestResourceStream("ui.xaml")) W = (Window)XamlReader.Load(s); D = W.Dispatcher;
            try { using (var s = Assembly.GetExecutingAssembly().GetManifestResourceStream("icon.ico")) W.Icon = BitmapFrame.Create(s, BitmapCreateOptions.None, BitmapCacheOption.OnLoad); } catch { }
            at = E.C.packs.Any(p => p.id == E.C.active) || E.C.friends.Any(p => p.id == E.C.active) ? E.C.active : E.C.packs[0].id;
            W.AddHandler(ButtonBase.ClickEvent, new RoutedEventHandler(Click)); EventManager.RegisterClassHandler(typeof(MenuItem), MenuItem.ClickEvent, new RoutedEventHandler((o, a) => { if (W.IsLoaded) Click(o, a); })); F<TextBox>("Find").TextChanged += (o, a) => { Vis("FindHint", F<TextBox>("Find").Text == ""); Shelve(); }; foreach (var n in new[] { "Top", "Packs", "Friends", "HeadsetCard", "Installed" }) F<ListBox>(n).SelectionChanged += Picked;
            F<TextBox>("PackName").LostKeyboardFocus += (o, a) => Rename(); F<TextBox>("PackName").KeyDown += (o, a) => { if (a.Key == Key.Enter) { Rename(); Keyboard.ClearFocus(); } }; F<TextBox>("LinkBox").GotKeyboardFocus += (o, a) => F<TextBox>("LinkBox").SelectAll();
            W.PreviewKeyDown += (o, a) => { if (F<Grid>("Dialog").Visibility == Visibility.Visible) { if (a.Key == Key.Escape) { Close(false); a.Handled = true; } if (a.Key == Key.Enter && !F<Button>("DNo").IsKeyboardFocused) { Close(true); a.Handled = true; } } };
            W.DragOver += (o, a) => { a.Effects = a.Data.GetDataPresent(DataFormats.FileDrop) && (Own != null || at == LibId) ? DragDropEffects.Copy : DragDropEffects.None; a.Handled = true; }; W.Drop += (o, a) => { var f = a.Data.GetData(DataFormats.FileDrop) as string[]; if (f != null) Dropped(f); };
            E.Changed += () => D.BeginInvoke(new Action(() => { Cable(); Show(); })); E.Progress += (s, p) => D.BeginInvoke(new Action(() => Doing(s, p))); W.Closing += Closing; forPack = Own != null ? at : E.C.packs[0].id; Doing("", -1); Show();
        }
        OwnPack Own { get { return E.C.packs.FirstOrDefault(p => p.id == at); } }
        FriendPack Other { get { return E.C.friends.FirstOrDefault(p => p.id == at); } }

        // ---- timers
        public void Begin()
        {
            if (System.Threading.SynchronizationContext.Current == null) System.Threading.SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext(D));   // without this every timer goes on outside the window's thread and fails
            Every(5, async () => { if (await Task.Run(() => E.Lib.Scan())) { shelved = ""; shown = ""; Show(); } });
            Every(4, async () => { await E.Watch(); if (!E.C.autoHeadset || busy || !E.Waiting || !E.C.put.ContainsKey(E.Plugged.serial)) return; if (await E.H.Playing(E.Plugged.serial)) Tell("There are changes for the headset. They are copied when you close the game.", false); else await Put(E.C.active, true); });
            Every(5, async () => { await E.Books(); if (at != HeadsetId && !busy) Show(); }); Every(45, async () => { foreach (var f in E.C.friends.Where(E.Asks).ToList()) await Renew(f, false); });
            Every(6 * 3600, () => LookNew(false)); Every(6 * 3600, E.Compare); Guard(() => { E.Door(); return Task.FromResult(0); }); Every(6 * 3600, async () => { if (E.C.internet && E.Host.Running) await E.Outside(true); });
        }
        async void Every(int seconds, Func<Task> f) { while (!quitting) { try { await f(); } catch (Exception x) { System.Diagnostics.Trace.WriteLine(x); if (x is HeadsetError || x is InvalidOperationException) Tell(x.Message, true); } await Task.Delay(seconds * 1000); } }
        async void Guard(Func<Task> f) { try { await f(); } catch (OperationCanceledException) { Tell("Stopped.", false); } catch (Exception x) { Tell(x.Message, true); } }

        // ---- drawing
        void Tell(string s, bool bad) { last = s; var t = F<TextBlock>("Status"); t.Text = s; t.Foreground = B(bad ? "Ketchup" : "Dim"); }
        void Doing(string s, double p) { bool on = p >= 0; var b = F<ProgressBar>("Bar"); b.Visibility = F<Button>("StopBtn").Visibility = on ? Visibility.Visible : Visibility.Collapsed; if (on) { b.Value = p; var t = F<TextBlock>("Status"); t.Text = s + (p > 0 && p < 1 ? "  " + (int)(p * 100) + " %" : ""); t.Foreground = B("Text"); } else F<TextBlock>("Status").Text = last; }
        void Vis(string n, bool on) { ((UIElement)W.FindName(n)).Visibility = on ? Visibility.Visible : Visibility.Collapsed; }
        string HeadState(string id) { return E.C.active != id ? null : E.Plugged == null ? "On the headset" : E.Waiting ? "Changes not on the headset yet" : "On the headset, up to date"; }

        // ---- the tab "Installed Mods": it comes when a headset is plugged in and goes when it is unplugged
        string cable = "", before = ""; DateTime gone = DateTime.MinValue; bool wasOpen;
        void Cable()
        {
            var now = E.Plugged == null ? "" : E.Plugged.serial; if (now == cable) return; bool came = cable == ""; cable = now; there = null; thereNote = "";
            if (now == "") { gone = DateTime.Now; wasOpen = at == HeadsetId; if (wasOpen && before != "") at = before; return; }
            // a loose cable comes and goes: then it only opens again if it was open. Someone who is typing isn't interrupted.
            bool typing = F<Grid>("Dialog").Visibility == Visibility.Visible || F<TextBox>("PackName").IsKeyboardFocused || sharing || busy;
            if (came && at != HeadsetId && at != LibId && at != ToolsId && at != OfficialId && !typing && (wasOpen || DateTime.Now - gone > TimeSpan.FromSeconds(20))) { before = at; at = HeadsetId; }
            Look(); Guard(E.Compare);
        }
        string Installed() { var m = E.Plugged.model != "" ? E.Plugged.model : "Headset"; return m + ", " + (there != null ? Say.Mods(there.Count(x => x.on && !x.plugin)) + " on" : looking ? "looking…" : "plugged in"); }

        public void Show()
        {
            if (Own == null && Other == null && at != HeadsetId && at != ToolsId && at != OfficialId && !(at == LibId && E.Lib.Exists)) at = E.C.packs[0].id; if (Own != null) forPack = at; if (!E.C.packs.Any(p => p.id == forPack)) forPack = E.C.packs[0].id; filling = true;
            try
            {
                Fill("Top", new[] { E.Lib.Exists ? new PackRow { Id = LibId, Name = "Gun library", Sub = E.Lib.Items.Count == 0 ? "reading…" : E.Lib.Items.Count + " guns, parts and mods", Tint = B("Dim") } : null, new PackRow { Id = OfficialId, Name = OfficialName, Sub = E.SetNew != "" ? "FootlongMods " + E.SetNew + " is out" : "by STALKERLOVESONG", Tint = B(E.SetNew != "" ? "Mustard" : "Dim") }, new PackRow { Id = ToolsId, Name = "Tools and check-up", Sub = "Gun Balance, help", Tint = B("Dim") } }.Where(x => x != null));
                Fill("Packs", E.C.packs.Select(p => { var h = HeadState(p.id); return new PackRow { Id = p.id, Name = p.name, Sub = h ?? (E.Count(p) + (p.shared ? ", shared" : "")), Tint = h != null ? B(E.Waiting ? "Mustard" : "Relish") : B("Dim") }; }));
                Fill("Friends", E.C.friends.Select(p => { string n; E.FriendNote.TryGetValue(p.id, out n); var h = HeadState(p.id); return new PackRow { Id = p.id, Name = p.name, Sub = h ?? n ?? Say.Mods(p.files.Count), Tint = h != null ? B(E.Waiting ? "Mustard" : "Relish") : B("Dim") }; }));
                bool on = E.Plugged != null; Vis("Installed", on); Vis("HeadsetCard", !on); Fill("Installed", on ? new[] { new PackRow { Id = HeadsetId, Name = "Installed Mods", Sub = Installed(), Tint = B("Relish") } } : new PackRow[0]); Fill("HeadsetCard", new[] { new PackRow { Id = HeadsetId, Name = "Headset", Sub = E.HeadsetNote, Tint = B("Dim") } });
                var o = Own; var f = Other; bool head = at == HeadsetId, lib = at == LibId, tools = at == ToolsId || at == OfficialId; Vis("PullBtn", head && E.Lib.Exists && on); F<Button>("PullBtn").IsEnabled = !busy; Vis("RecheckBtn", tools); F<Button>("RecheckBtn").IsEnabled = !checking; Vis("LibBar", lib); Vis("LibView", lib); Vis("Tools", !lib && !tools); Vis("ChooseBtn", E.Lib.Exists); Vis("ShareBtn", o != null); Vis("CheckBtn", f != null); Vis("RefreshBtn", head); Vis("PutBtn", !head && !tools); F<Button>("PutBtn").IsEnabled = !busy; Vis("AddBar", o != null); Vis("AutoOn", head); F<CheckBox>("AutoOn").IsChecked = E.C.autoHeadset;
                Vis("DropBtn", !head && !lib && !tools && (f != null || E.C.packs.Count > 1)); F<Button>("DropBtn").Content = f != null ? "Leave this pack" : "Delete this pack"; Vis("SharePanel", o != null && sharing); F<Button>("ShareBtn").Content = sharing ? "Hide link" : o != null && o.shared ? "Show link" : "Share"; var name = F<TextBox>("PackName"); name.IsReadOnly = o == null; if (!name.IsKeyboardFocused) name.Text = o != null ? o.name : f != null ? f.name : lib ? "Gun library" : at == OfficialId ? OfficialName : tools ? "Tools and check-up" : on ? "Installed Mods" : "Headset";
                if (lib) { Shelve(); Vis("Rows", false); Vis("Empty", false); return; }
                List<Row> rows = at == OfficialId ? OfficialRows() : tools ? ToolRows() : o != null ? OwnRows(o) : f != null ? FriendRows(f) : HeadRows(); var list = F<ListBox>("Rows"); var key = string.Join("\n", rows.Select(r => r.Title + r.Sub + r.Note + r.On + r.Enabled)); if (at + key != shown) { shown = at + key; list.ItemsSource = rows; }
                bool none = rows.Count == 0; Vis("Rows", !none); Vis("Empty", none); if (none) Blank(o, f);
                if (o != null) Sharing(o);
            }
            finally { filling = false; }
        }
        string shown = ""; bool sharing;
        void Fill(string n, IEnumerable<PackRow> r)
        {
            var b = F<ListBox>(n); var l = r.ToList(); var old = b.ItemsSource as List<PackRow>;
            if (old == null || old.Count != l.Count || old.Zip(l, (x, y) => x.Id == y.Id && x.Name == y.Name && x.Sub == y.Sub && x.Tint == y.Tint).Contains(false)) b.ItemsSource = l; else l = old; b.SelectedItem = l.FirstOrDefault(x => x.Id == at);
        }
        static string What(ModInfo i) { return string.Join("  ·  ", new[] { i.Kind, i.Version != "" ? "version " + i.Version : "", i.Author != "" && i.Author != "me" ? "by " + i.Author : "", Say.Mb(i.Size) }.Where(x => x != "")); }
        List<Row> OwnRows(OwnPack p)
        {
            var had = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase); long all = 0; int n = 0, kept = 0; var l = new List<Row>(); var got = E.Lib.Of(p.picks).Where(i => i.Info.Problem == "").ToList(); int things = got.Count;
            foreach (var g in got.GroupBy(i => i.Group))
            {
                long size = g.Sum(i => i.Info.Size); all += size; kept += g.Count(i => i.Info.Private); foreach (var i in g) foreach (var x in i.Info.Inside) had[x] = "“" + i.Name + "” from the library"; int of = E.Lib.Items.Count(i => i.Group == g.Key);
                l.Add(new Row { Entry = g.First(), Title = g.Key, Sub = (g.Count() == of ? "all " + of : g.Count() + " of " + of) + "  ·  " + Say.Mb(size) + (g.Count() <= 4 ? "  ·  " + string.Join(", ", g.Select(i => i.Name)) : ""), On = true, CanSwitch = Visibility.Collapsed, CanRemove = Visibility.Visible, Do = "Change", Act = "change", Tint = B("Dim"), Note = p.shared || sharing ? g.All(i => i.Info.Private) ? "Private: stays on your PC" : g.Any(i => i.Info.Private) ? "Some are private and stay on your PC" : "" : "" });
            }
            foreach (var i in got) foreach (var m in E.Lib.Missing(i, got)) { l.Insert(0, new Row { Entry = m, Title = i.Name + " has no " + i.Lacks(m), Sub = "To be found in " + m.Name, On = true, CanSwitch = Visibility.Collapsed, CanRemove = Visibility.Visible, Do = "Add " + m.Name, Act = "addmag", Tint = B("Dim") }); }
            foreach (var m in p.mods)
            {
                var i = ModInfo.Of(m.path); var r = new Row { Entry = m, Title = i.Name, Sub = i.Problem == "" ? What(i) : m.path, On = m.on, CanSwitch = Visibility.Visible, CanRemove = Visibility.Visible, Tint = B("Dim") };
                if (i.Problem != "") { r.Note = i.Problem; r.Tint = B("Ketchup"); }
                else if (m.on)
                {
                    n++; all += i.Size; if (i.Private) kept++; string twice = i.Inside.Select(x => { string t; return had.TryGetValue(x, out t) ? t : null; }).FirstOrDefault(x => x != null); foreach (var x in i.Inside) if (!had.ContainsKey(x)) had[x] = i.Name;
                    if (twice != null) { r.Note = "Has the same things as " + twice + ". Switch one of them off."; r.Tint = B("Ketchup"); } else if (i.Size > 150L << 20) { r.Note = "Over 150 MB: slow for friends to join"; r.Tint = B("Mustard"); } else if (i.Private && (p.shared || sharing)) r.Note = "Private: stays on your PC";
                }
                l.Add(r);
            }
            F<TextBlock>("Summary").Text = p.mods.Count + things == 0 ? "Nothing in it yet" : (things > 0 ? things + " from the library" + (n > 0 ? ", " + Say.Mods(n) : "") : Say.Mods(n) + " on") + ", " + Say.Mb(all); keptNow = kept; return l;
        }
        int keptNow;
        List<Row> FriendRows(FriendPack p)
        {
            string n; E.FriendNote.TryGetValue(p.id, out n); F<TextBlock>("Summary").Text = string.Join("  ·  ", new[] { Say.Mods(p.files.Count) + ", " + Say.Mb(p.files.Sum(x => x.size)), n ?? "", p.lastOk != "" ? "last checked " + p.lastOk : "" }.Where(x => x != "")) + (p.kept > 0 ? "\nThe host also has " + Say.Mods(p.kept) + " that " + (p.kept == 1 ? "is" : "are") + " private and not in this link." : "");
            return p.files.Select(x => new Row { Title = x.title != "" ? x.title : x.name, Sub = string.Join("  ·  ", new[] { x.version != "" ? "version " + x.version : "", Say.Mb(x.size) }.Where(y => y != "")), On = true, CanSwitch = Visibility.Collapsed }).ToList();
        }
        List<Row> HeadRows()
        {
            F<TextBlock>("Summary").Text = E.HeadsetNote; if (there == null || E.Plugged == null) return new List<Row>(); var mods = there.Where(x => !x.plugin).ToList(); int off = mods.Count(x => !x.on), dll = there.Count - mods.Count;
            F<TextBlock>("Summary").Text = E.HeadsetNote + "  ·  " + Say.Mods(mods.Count - off) + " on" + (off > 0 ? ", " + off + " off" : "") + (dll > 0 ? ", " + dll + (dll == 1 ? " plugin" : " plugins") : "") + ", " + Say.Mb(there.Sum(x => x.size));
            return there.OrderByDescending(x => x.clash != "" && x.on).ThenBy(x => x.plugin).ThenBy(x => x.title, StringComparer.OrdinalIgnoreCase).Select(x => new Row { Entry = x, Title = x.title, Sub = x.name + "  ·  " + Say.Mb(x.size), On = x.on, Enabled = !busy, CanSwitch = x.plugin ? Visibility.Hidden : Visibility.Visible, CanRemove = x.plugin ? Visibility.Hidden : Visibility.Visible, Do = "Uninstall", Act = "uninstall", Note = x.plugin ? "Plugin, always on" : x.clash != "" && x.on ? "Has the same things as " + x.clash + ". Switch one of them off." : x.inPack ? "In the pack you use" : !x.on ? "Off" : x.mine ? "" : "Put here without this program", Tint = B(x.clash != "" && x.on ? "Ketchup" : "Dim") }).ToList();
        }
        void Blank(OwnPack o, FriendPack f)
        {
            var t = F<TextBlock>("EmptyText"); var b = F<Button>("EmptyBtn"); b.Visibility = Visibility.Visible;
            if (at == ToolsId || at == OfficialId) { t.Text = "Checking…"; b.Visibility = Visibility.Collapsed; }
            else if (o != null && E.Lib.Exists) { t.Text = "This pack is empty. Choose guns from the library, then press “Put on headset”. Other mods: drop the .mustard files here."; b.Content = "Choose guns"; b.Tag = "choose"; }
            else if (o != null) { t.Text = "This pack is empty. Add your .mustard files, switch on the ones you want, then press “Put on headset”."; b.Content = "Add mods"; b.Tag = "add"; }
            else if (f != null) { t.Text = p0(f); b.Content = "Check for updates"; b.Tag = "check"; }
            else if (E.H.Adb == null) { t.Text = "To copy mods over USB this program needs adb, a small tool from Google. It comes with SideQuest, so if you install that it is found by itself. If you already have it, choose adb.exe."; b.Content = "Choose adb.exe"; b.Tag = "adb"; }
            else if (E.Plugged == null) { t.Text = E.HeadsetNote + ". Connect it with a USB cable, put it on and press Allow. The headset needs developer mode."; b.Visibility = Visibility.Collapsed; }
            else { t.Text = looking ? "Looking at the headset…" : thereNote != "" ? thereNote : "There are no mods on the headset yet."; b.Visibility = Visibility.Collapsed; }
        }
        static string p0(FriendPack f) { return f.lastOk == "" ? "Nothing has arrived yet." : "The host's pack has no mods in it that can be shared."; }
        void Sharing(OwnPack p)
        {
            F<CheckBox>("ShareOn").IsChecked = p.shared; Vis("ShareMore", p.shared); F<CheckBox>("NetOn").IsChecked = E.C.internet; F<CheckBox>("BackOn").IsChecked = E.C.background; if (!p.shared) return;
            var k = E.LinkOf(p); var b = F<TextBox>("LinkBox"); if (b.Text != k) b.Text = k; F<TextBlock>("ShareNote").Text = "Send this link to your friends. They choose “Join with a link”, and from then on their pack follows yours by itself while this program is open. If Windows asks about the network, press Allow." + (keptNow > 0 ? "\n" + Say.Mods(keptNow) + " in this pack " + (keptNow == 1 ? "stays" : "stay") + " on your PC, because " + (keptNow == 1 ? "it is" : "they are") + " marked private." : "");
            F<TextBlock>("NetNote").Text = E.C.internet ? E.NetNote : "Off: works on the same Wi-Fi, or over a VPN like Tailscale or Radmin VPN."; List<Visitor> v; lock (E.Visitors) v = E.Visitors.Where(x => x.pack == p.name && x.at > DateTime.Now.AddMinutes(-3)).ToList(); F<TextBlock>("Visits").Text = v.Count == 0 ? "" : "Here now: " + string.Join(", ", v.Select(x => x.name + " (" + x.doing + ")").Distinct());
        }

        // ---- doing
        void Picked(object o, SelectionChangedEventArgs a) { if (filling) return; var r = ((ListBox)o).SelectedItem as PackRow; if (r == null || r.Id == at) return; if (F<TextBox>("PackName").IsKeyboardFocused) { Rename(); Keyboard.ClearFocus(); } at = r.Id; sharing = false; Show(); if (at == HeadsetId) Look(); if (at == ToolsId || at == OfficialId) Recheck(); }
        void Rename() { var o = Own; var n = Link.Clean(F<TextBox>("PackName").Text); if (o == null || n == "" || n == o.name) return; o.name = n; E.Save(); Show(); }
        void Click(object s, RoutedEventArgs a)
        {
            var b = a.OriginalSource as FrameworkElement; if (b == null || b.Tag == null) return; var row = b.DataContext as Row; bool on = (b as CheckBox) != null && ((CheckBox)b).IsChecked == true;
            switch (b.Tag as string)
            {
                case "new": var p = new OwnPack { id = Engine.Id(), name = "New pack" }; E.C.packs.Add(p); at = p.id; E.Save(); Show(); F<TextBox>("PackName").Focus(); F<TextBox>("PackName").SelectAll(); break;
                case "add": var d = new Microsoft.Win32.OpenFileDialog { Multiselect = true, Filter = "H3VR2 mods (*.mustard)|*.mustard", Title = "Add mods" }; if (d.ShowDialog(W) == true) Add(d.FileNames); break;
                case "folder": using (var f = new System.Windows.Forms.FolderBrowserDialog { Description = "Add every .mustard file in this folder and the folders inside it" }) if (f.ShowDialog() == System.Windows.Forms.DialogResult.OK) Add(new[] { f.SelectedPath }); break;
                case "row": if (row.Entry is ModEntry) { ((ModEntry)row.Entry).on = on; E.Save(); shown = ""; Show(); Books(); } else Flip((OnHeadset)row.Entry, on); break;
                case "remove": if (Own != null) { Own.mods.Remove((ModEntry)row.Entry); E.Save(); Show(); Books(); } break;
                case "uninstall": Uninstall((OnHeadset)row.Entry); break;
                case "tile": Tick((Tile)b.DataContext, ((ToggleButton)b).IsChecked == true); break;
                case "shelf": var sh = (Shelf)b.DataContext; Choose(sh.Tiles.Select(t => t.Item).ToList(), !sh.Full); break;
                case "chip": if (!filling) { chip = (string)b.DataContext; Shelve(); F<ScrollViewer>("LibView").ScrollToTop(); } break;
                case "for": if (!filling) { forPack = (string)b.DataContext; Show(); } break;
                case "choose": Library(null); break;
                case "change": Library(((LibItem)row.Entry).Collection); break;
                case "addmag": Own.picks.Add(((LibItem)row.Entry).Id); E.Save(); Show(); break;
                case "itemfolder": Open("explorer.exe", "/select,\"" + ((Tile)b.DataContext).Item.Path + "\""); break;
                case "itemback": Before(((Tile)b.DataContext).Item); break;
                case "pull": Guard(Pull); break;
                case "recheck": Recheck(); Guard(() => LookNew(false)); break;
                case "looknew": Guard(() => LookNew(true)); break;
                case "selfupdate": NewVersion(); break;
                case "mods": GetMods(); break;
                case "spack": GetPack((StalkerPack)row.Entry); break;
                case "anvil": Open(Stalker.Page(Stalker.Editor), ""); break;
                case "h3loader": Open(Stalker.Page(Stalker.Installer), ""); break;
                case "balance": Open(Balance, ""); break;
                case "openhome": Open("explorer.exe", "\"" + (E.Lib.Exists ? E.Lib.Dir : E.Home) + "\""); break;
                case "howto": Open(Path.Combine(E.Home, "START HERE.txt"), ""); break;
                case "seehead": at = HeadsetId; Show(); Look(); break;
                case "put": var id = at == LibId ? forPack : at; Guard(() => Put(id, false)); break;
                case "share": if (sharing) { sharing = false; Show(); } else if (Own.shared) { sharing = true; Show(); } else ShareOn(true); break;
                case "shareOn": ShareOn(on); break;
                case "copy": try { Clipboard.SetText(F<TextBox>("LinkBox").Text); Tell("Link copied.", false); } catch { F<TextBox>("LinkBox").Focus(); Tell("Another program is using the clipboard. Press Ctrl+C now.", true); } break;
                case "newlink": NewLink(); break;
                case "netOn": Guard(() => E.Outside(on)); break;
                case "backOn": E.C.background = on; E.Save(); break;
                case "autoOn": E.C.autoHeadset = on; E.Save(); break;
                case "join": Join(); break;
                case "check": var o = Other; Guard(() => Renew(o, true)); break;
                case "refresh": Look(); break;
                case "drop": Drop(); break;
                case "adb": var q = new Microsoft.Win32.OpenFileDialog { Filter = "adb.exe|adb.exe", Title = "Choose adb.exe" }; if (q.ShowDialog(W) == true) { E.C.adb = E.H.Adb = q.FileName; E.Save(); Guard(E.Watch); } break;
                case "stop": E.Halt(); break;
                case "dyes": Close(true); break;
                case "dno": Close(false); break;
            }
        }
        void Books() { Guard(E.Books); }
        async void Add(string[] what)
        {
            var p = Own; if (p == null) return; var l = new List<string>(); foreach (var x in what) try { if (Directory.Exists(x)) l.AddRange(Directory.GetFiles(x, "*.mustard", SearchOption.AllDirectories)); else if (x.EndsWith(".mustard", StringComparison.OrdinalIgnoreCase)) l.Add(x); } catch { }
            var add = l.Where(x => !p.mods.Any(m => string.Equals(m.path, x, StringComparison.OrdinalIgnoreCase))).OrderBy(x => x, StringComparer.OrdinalIgnoreCase).ToList(); if (add.Count > 5) Tell("Reading " + Say.Mods(add.Count) + "…", false); int swapped = 0; await Task.Run(() => { foreach (var x in add) ModInfo.Of(x); }); add = H3ModLoader.Library.Newest(add); foreach (var x in add) { var id = ModInfo.Of(x).Id; if (id != "") { swapped += p.mods.RemoveAll(m => string.Equals(ModInfo.Of(m.path).Id, id, StringComparison.OrdinalIgnoreCase)); if (!E.Lib.Items.Any(i => string.Equals(i.Path, x, StringComparison.OrdinalIgnoreCase))) swapped += p.picks.RemoveAll(k => string.Equals(k, id, StringComparison.OrdinalIgnoreCase)); } } foreach (var x in add.ToList()) { var li = E.Lib.Items.FirstOrDefault(i => string.Equals(i.Path, x, StringComparison.OrdinalIgnoreCase)); if (li != null) { if (!p.picks.Contains(li.Id)) p.picks.Add(li.Id); } else p.mods.Add(new ModEntry { path = x }); } E.Save(); Show(); Books(); Tell(add.Count > 0 ? Say.Mods(add.Count) + " added." + (swapped > 0 ? " " + (swapped == 1 ? "One" : swapped.ToString()) + " of them took the place of an older copy in this pack." : "") : l.Count > 0 ? "Those are already in the pack." : "There are no .mustard files in that.", add.Count + l.Count == 0);
        }
        void ShareOn(bool on)
        {
            var p = Own; if (p == null) return; p.shared = on; if (on && p.key == "") p.key = Link.NewKey(); sharing = true; E.Save(); Guard(async () => { E.Door(); await E.Books(); if (on && E.C.internet && E.C.publicAddress == "") await E.Outside(true); Show(); }); Show();
        }
        async void NewLink() { var p = Own; if (await AskFor("Make a new link?", "The old link stops working. Friends who already joined need the new one to keep getting updates.", "Make a new link", null)) { p.key = Link.NewKey(); E.Save(); Guard(async () => { await E.Books(); Show(); Tell("New link made. Send it to the friends who should stay.", false); }); } }
        async void Drop()
        {
            var p = Own; var f = Other; if (!await AskFor(p != null ? "Delete the pack “" + p.name + "”?" : "Leave “" + f.name + "”?", p != null ? "Only this list goes away. Your mod files stay where they are, and the headset stays as it is." : "The copies this program downloaded are deleted from this PC. The headset stays as it is until you put another pack on it.", p != null ? "Delete the list" : "Leave", null)) return;
            if (p != null) { E.C.packs.Remove(p); if (E.C.active == p.id) E.C.active = ""; E.Save(); Guard(async () => { p.shared = false; await E.Books(); E.Door(); await Task.Run(() => E.Forget(p)); }); } else E.Leave(f); at = E.C.packs[0].id; Show();
        }
        async void Join()
        {
            string t = ""; try { t = Clipboard.ContainsText() ? Clipboard.GetText() : ""; } catch { }
            if (!await AskFor("Join a friend's pack", "Paste the link your friend sent you. Only join links from people you know.", "Join", Link.Read(t) != null ? t.Trim() : "")) return; var l = Link.Read(F<TextBox>("DBox").Text); if (l == null) { Tell("That isn't a link from this program. It starts with h3mods://", true); return; }
            if (E.C.player == "Player" && await AskFor("What should your friend see?", "A name for the host's list, so they know who is here.", "OK", "Player")) { var n = Link.Clean(F<TextBox>("DBox").Text); if (n != "") E.C.player = n; E.Save(); }
            Guard(async () => { var f = await E.Join(l); at = f.id; Show(); Tell("Joined " + f.name + ". It follows the host by itself while this program is open.", false); });
        }
        async Task Renew(FriendPack f, bool loud) { try { var news = await E.Renew(f); if (news || loud) Tell(news ? f.name + " was updated to match the host." : f.name + " is the same as the host's.", false); } catch (Exception x) { if (loud) { if (x is OperationCanceledException) throw; Tell(x.Message, true); } } }
        async Task Put(string id, bool self)
        {
            if (busy) return; busy = true; Show(); try { Tell(await E.Put(id), false); } catch (Exception) { if (self && E.Plugged != null) E.C.put.Remove(E.Plugged.serial); throw; } finally { busy = false; Show(); if (E.Plugged != null) Look(); }
        }
        async void Look() { if (looking) { again = true; return; } looking = true; do { again = false; thereNote = ""; Show(); var who = cable; try { var l = await E.Look(); if (who == cable) there = l; else again = cable != ""; } catch (Exception x) { there = null; thereNote = x.Message; } } while (again); looking = false; Show(); }
        bool again;
        async void Flip(OnHeadset o, bool on) { if (busy) return; busy = true; try { await E.Flip(o.name, on); o.on = on; Tell(o.title + (on ? " is on." : " is off. It stays on the headset.") + " This counts from the next start of the game.", false); } catch (Exception x) { Tell(x.Message, true); } busy = false; shown = ""; Show(); }
        async void Uninstall(OnHeadset o)
        {
            var d = E.Plugged; if (busy || d == null) return; bool kept = false; int n = 1; await Task.Run(() => { kept = E.Kept(o); n = E.Things(o); });
            var t = (n > 1 ? "This one file has " + n + " things in it, and all of them are deleted from the headset." : "It is deleted from the headset.") + " That frees " + Say.Mb(o.size) + "." + (kept ? " The copy on this PC stays, so you can put it back." : " There is no copy on this PC, so you can't get it back." + (E.Lib.Exists ? " To keep one, press Cancel and then “Save all to this PC”." : ""));
            if (o.inPack) t += "\n\nIt is part of the pack you use and comes back when that pack is copied again. " + (n > 1 ? "To lose it for good, or only some of what is in it, change the pack." : "Take it out of the pack too if you don't want it any more.");
            if (!await AskFor("Uninstall “" + o.title + "”?", t, "Uninstall", null)) return; if (busy) { Tell("The headset is busy. Try again in a moment, nothing was deleted.", true); return; }
            busy = true; shown = ""; Show(); try { await E.Uninstall(d.serial, o); if (there != null) there.Remove(o); Tell(o.title + " is uninstalled. This counts from the next start of the game.", false); } catch (Exception x) { Tell(x.Message, true); } busy = false; shown = ""; Show(); Look();
        }

        // ---- the library
        string forPack = "", chip = "All", shelved = "", chips = ""; bool checking, recheck; List<Check> checks, official; readonly Dictionary<string, Tile> tiles = new Dictionary<string, Tile>(); List<Shelf> shelves = new List<Shelf>();
        OwnPack For { get { return E.C.packs.First(p => p.id == forPack); } }
        void Library(string collection) { if (Own != null) forPack = at; at = LibId; chip = collection ?? (For.picks.Count > 0 ? "Chosen" : "All"); if (collection == null) chip = "All"; F<TextBox>("Find").Text = ""; sharing = false; Show(); F<ScrollViewer>("LibView").ScrollToTop(); }
        void Shelve()
        {
            if (at != LibId) return; var p = For; var chosen = E.Lib.Of(p.picks); var ids = new HashSet<string>(chosen.Select(i => i.Id)); F<TextBlock>("Summary").Text = chosen.Count == 0 ? "Click the guns you want. They go into the pack below." : chosen.Count + " chosen, " + Say.Mb(chosen.Sum(i => i.Info.Size)) + ". Press “Put on headset” when you're done."; bool was = filling; filling = true;
            try
            {
                var names = new[] { "All", "Chosen" }.Concat(E.Lib.Items.Select(i => i.Collection).Distinct()).ToList(); if (!names.Contains(chip)) chip = "All"; var k = string.Join("|", names) + "#" + chip + "#" + string.Join("|", E.C.packs.Select(x => x.id + x.name)) + "#" + forPack;
                if (k != chips) { chips = k; Chips("Chips", "chip", names.Select(x => new KeyValuePair<string, string>(x, x)), chip); Chips("ForChips", "for", E.C.packs.Select(x => new KeyValuePair<string, string>(x.id, x.name)), forPack); }
                var words = F<TextBox>("Find").Text.Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries); var show = E.Lib.Items.Where(i => (chip == "All" || (chip == "Chosen" ? ids.Contains(i.Id) || keepShown.Contains(i.Id) : i.Collection == chip)) && words.All(w => (i.Name + " " + i.Group + " " + i.Info.Name).IndexOf(w, StringComparison.OrdinalIgnoreCase) >= 0)).ToList();
                var key = forPack + string.Join("|", show.Select(i => i.Id + i.Info.Time.Ticks));
                if (key != shelved) { shelved = key; keepShown = chip == "Chosen" ? new HashSet<string>(show.Select(i => i.Id)) : new HashSet<string>(); shelves = show.GroupBy(i => i.Group).Select(g => new Shelf { Title = g.Key, Tiles = g.Select(TileOf).ToList() }).ToList(); Mark(chosen, ids); F<ItemsControl>("Shelves").ItemsSource = shelves; } else Mark(chosen, ids);
            }
            finally { filling = was; }
        }
        HashSet<string> keepShown = new HashSet<string>();   // under "Chosen" a tile you click off stays until you go elsewhere, so a slip is easy to undo
        void Chips(string n, string tag, IEnumerable<KeyValuePair<string, string>> l, string now) { var w = F<WrapPanel>(n); w.Children.Clear(); foreach (var x in l) w.Children.Add(new RadioButton { Content = x.Value, DataContext = x.Key, Tag = tag, GroupName = n, Style = (Style)W.FindResource("Chip"), IsChecked = x.Key == now }); }
        Tile TileOf(LibItem i)
        {
            Tile t; var k = i.Path + i.Info.Time.Ticks + i.Picture; if (tiles.TryGetValue(k, out t)) { t.Item = i; t.HasOld = E.Lib.Last(i) != null; return t; } t = new Tile { Item = i, HasOld = E.Lib.Last(i) != null }; var from = E.Lib.Missing(i, new LibItem[0]).FirstOrDefault();
            t.Tip = i.Name + "\n" + string.Join("  ·  ", new[] { i.Info.Version != "" ? "version " + i.Info.Version : "", Say.Mb(i.Info.Size) }.Where(x => x != "")) + (from != null ? "\nIts " + i.Lacks(from) + (i.Lacks(from) == "magazine" ? " comes with " : " come with ") + from.Name + (from.Collection == from.Name ? "" : " (" + from.Collection + ")") : i.Info.Gun && i.Info.Gives.Count > 0 ? "\nComes with its own magazine" : ""); return tiles[k] = t;
        }
        void Mark(List<LibItem> chosen, HashSet<string> ids)
        {
            foreach (var s in shelves) { foreach (var t in s.Tiles) { var i = t.Item; t.On = ids.Contains(i.Id); var need = t.On ? E.Lib.Missing(i, chosen).FirstOrDefault() : null; t.Sub = i.Info.Problem != "" ? i.Info.Problem : need != null ? "No " + i.Lacks(need) + ": add " + need.Name : i.Info.Gun ? i.Info.Gives.Count > 0 ? "own magazine, " + Say.Mb(i.Info.Size) : Say.Mb(i.Info.Size) : (i.Info.Type == "level" ? "map, " : "") + Say.Mb(i.Info.Size); t.Tint = B(i.Info.Problem != "" ? "Ketchup" : need != null ? "Mustard" : "Dim"); } s.Tell(); }
        }
        void Tick(Tile t, bool on) { if (on && t.Item.Info.Problem != "") { t.On = true; t.On = false; Tell(t.Title + " can't be used: " + t.Item.Info.Problem, true); return; } Choose(new List<LibItem> { t.Item }, on); }
        void Choose(List<LibItem> what, bool on)
        {
            var p = For; var chosen = E.Lib.Of(p.picks); var note = what.Count == 1 ? what[0].Name + (on ? " added to " : " taken out of ") + p.name + "." : Say.Things(what.Count) + (on ? " added to " : " taken out of ") + p.name + "."; bool warn = false;
            if (on) { foreach (var i in what.Where(i => i.Info.Problem == "" && !chosen.Contains(i))) chosen.Add(i); var extra = new List<LibItem>(); var why = ""; foreach (var i in what) foreach (var m in E.Lib.Missing(i, chosen)) { var w = i.Lacks(m); why = why == "" || why == w ? w : "magazine and rounds"; chosen.Add(m); extra.Add(m); } if (extra.Count > 0) note += " " + string.Join(", ", extra.Select(m => m.Name)) + (extra.Count == 1 ? " was added too, because it has the " + why + "." : " were added too, because they have the " + why.Replace("magazine", "magazines") + "."); }
            else { var hurt = what.SelectMany(i => E.Lib.Left(i, chosen)).Distinct().Where(i => !what.Contains(i)).ToList(); chosen.RemoveAll(what.Contains); if (hurt.Count > 0) { warn = true; note += " Careful: " + string.Join(", ", hurt.Take(4).Select(i => i.Name)) + (hurt.Count > 4 ? "…" : "") + (hurt.Count == 1 ? " needs" : " need") + " its " + (what.Count == 1 ? hurt[0].Lacks(what[0]) : "magazine or rounds") + "."; } }
            var known = new HashSet<string>(E.Lib.Items.Select(i => i.Id), StringComparer.OrdinalIgnoreCase); p.picks = p.picks.Where(x => !known.Contains(x)).Concat(chosen.Select(i => i.Id)).ToList(); E.Save(); Tell(note, warn); Show(); Books();
        }
        /// <summary>Files dropped on the window: fixed versions go into the library, everything else into the pack or, in the library, next to the rest.</summary>
        async void Dropped(string[] what)
        {
            var l = new List<string>(); foreach (var x in what) try { if (Directory.Exists(x)) l.AddRange(Directory.GetFiles(x, "*.mustard", SearchOption.AllDirectories)); else if (x.EndsWith(".mustard", StringComparison.OrdinalIgnoreCase)) l.Add(x); } catch { }
            bool lib = at == LibId; if (!E.Lib.Exists) { Add(what); return; } if (l.Count == 0) { Tell("There are no .mustard files in that.", true); return; } Tell("Reading " + Say.Mods(l.Count) + "…", false);
            var inside = E.Lib.Dir.TrimEnd('\\') + "\\"; var known = await Task.Run(() => l.Where(f => { var i = ModInfo.Of(f); return i.Id != "" && E.Lib.Get(i.Id) != null && !Path.GetFullPath(f).StartsWith(inside, StringComparison.OrdinalIgnoreCase); }).ToList());
            if (known.Count > 0) await Take(known, false);   // the same mod again is an update, no question asked
            var rest = l.Except(known).ToList(); if (rest.Count == 0) return; if (lib) await Take(rest, true); else Add(rest.ToArray());
        }
        async Task Take(List<string> files, bool add)
        {
            try { var t = await Task.Run(() => E.Lib.Take(files, add)); shelved = ""; shown = ""; Show(); Books(); Tell(string.Join(" ", new[] { t.Updated.Count > 0 ? "Updated: " + Say.Few(t.Updated) + ". A right-click on " + (t.Updated.Count == 1 ? "it" : "one") + " in the library puts the old version back." : "", t.Added.Count > 0 ? "New in the library: " + Say.Few(t.Added) + "." : "", t.Same.Count > 0 ? "Already the same: " + Say.Few(t.Same) + "." : "", t.Bad.Count > 0 ? "Not taken: " + Say.Few(t.Bad) + "." : "" }.Where(x => x != "")), t.Bad.Count > 0); } catch (Exception x) { Tell(x.Message, true); }
        }
        async void Before(LibItem i) { if (!await AskFor("Put the version of “" + i.Name + "” from before back?", "The one that is there now is kept too, so you can switch back again the same way.", "Put it back", null)) return; Guard(async () => { bool ok = await Task.Run(() => E.Lib.Back(i)); shelved = ""; Show(); Tell(ok ? i.Name + " is back to the version from before." : "There is no version from before.", !ok); }); }
        async Task Pull() { if (busy) return; busy = true; Show(); try { Tell(await E.Pull(), false); } finally { busy = false; shelved = ""; Show(); } }

        // ---- tools
        string Balance { get { return Path.Combine(E.Home, "Tools", "Gun Balance", "Gun Balance.exe"); } }
        void Open(string what, string args) { try { System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(what, args) { UseShellExecute = true, WorkingDirectory = File.Exists(what) ? Path.GetDirectoryName(what) : "" }); } catch (Exception x) { Tell("That didn't open: " + x.Message, true); } }
        List<Row> ToolRows()
        {
            F<TextBlock>("Summary").Text = checking ? "Checking…" : checks == null ? "" : checks.Any(c => c.ok == false) ? "Something needs a look" : "Everything is fine"; var l = new List<Row>(); Action<string, string, string, string> add = (t, s, b, act) => l.Add(new Row { Title = t, Sub = s, On = true, CanSwitch = Visibility.Collapsed, CanRemove = Visibility.Visible, Do = b, Act = act });
            if (File.Exists(Balance)) add("Gun Balance", "Change what guns cost, their recoil, accuracy and how often they turn up", "Open", "balance"); if (E.Lib.Exists) add("Mods folder", "Every gun, part and sight in its own folder", "Open", "openhome"); if (File.Exists(Path.Combine(E.Home, "START HERE.txt"))) add("How it works", "The steps, sharing with friends and fixing a gun", "Open", "howto");
            if (SelfUpdate.On) add(news != null ? "Version " + news.version + " is ready" : "H3 Mod Loader " + SelfUpdate.Version, news != null ? "You have " + SelfUpdate.Version : "It looks for a newer version by itself", news != null ? "Update" : "Look now", news != null ? "selfupdate" : "looknew");
            if (checks != null) l.AddRange(checks.Select(Line)); return l;
        }
        Row Line(Check c) { return new Row { Title = c.title, Sub = c.text, On = true, CanSwitch = Visibility.Collapsed, CanRemove = c.act != "" ? Visibility.Visible : Visibility.Collapsed, Do = c.button, Act = c.act, Entry = c.item, Note = c.ok == true ? "OK" : c.ok == false ? "Needs a look" : "", Tint = B(c.ok == false ? "Ketchup" : "Relish") }; }
        List<Row> OfficialRows()
        {
            F<TextBlock>("Summary").Text = "by STALKERLOVESONG, not by the makers of the game" + (checking ? ". Checking…" : ""); var l = new List<Row>(); if (official == null) return l; l.AddRange(official.Select(Line));
            l.Add(new Row { Title = "Anvil", Sub = "The editor for your own guns, items, clothes and maps" + (E.Anvil != "" ? ". Newest version: " + E.Anvil : ""), On = true, CanSwitch = Visibility.Collapsed, CanRemove = Visibility.Visible, Do = "Open the page", Act = "anvil" }); l.Add(new Row { Title = "H3Loader", Sub = "Puts the mod loader into your own copy of the game", On = true, CanSwitch = Visibility.Collapsed, CanRemove = Visibility.Visible, Do = "Open the page", Act = "h3loader" }); return l;
        }
        News news;
        public async Task LookNew(bool loud) { try { news = await SelfUpdate.Look(); } catch (Exception x) { if (loud) Tell(x.Message, true); return; } var b = F<Button>("NewBtn"); Vis("NewBtn", news != null); if (news != null) b.Content = "Update to " + news.version; if (loud) Tell(news != null ? "Version " + news.version + " is ready." : "You have the newest version.", false); shown = ""; Show(); }
        public Action<string> Leave;   // the tests stay open
        async void NewVersion()
        {
            var n = news; if (n == null || busy) return; if (!await AskFor("Update H3 Mod Loader to " + n.version + "?", (n.notes.Trim() == "" ? "" : Short(n.notes) + "\n\n") + "It comes from " + SelfUpdate.Page.Replace("https://", "") + ". The program restarts, your packs stay as they are.", "Update", null)) return; if (busy) return; busy = true; Show();
            try { var exe = SelfUpdate.Me; var f = await SelfUpdate.Fetch(n, exe, (s, p) => D.BeginInvoke(new Action(() => Doing(s, p))), E.Stop.Token); SelfUpdate.Swap(f, exe); if (Leave != null) { Leave(exe); return; } SelfUpdate.Start(exe); quitting = true; W.Close(); }
            catch (OperationCanceledException) { Tell("Stopped. Nothing was changed.", false); } catch (Exception x) { Tell(x.Message, true); } finally { busy = false; if (!quitting) Show(); }
        }
        async void GetMods()
        {
            var s = E.Set; if (s == null || busy) return; if (!await AskFor("Put FootlongMods " + s.version + " on the headset?", (s.notes.Trim() == "" ? "" : Short(s.notes) + "\n\n") + "It comes from " + Stalker.Page(Stalker.Mods).Replace("https://", "") + ". Close H3VR2 first. The version from before is kept on the headset.", "Put it on", null)) return; Work(E.PutMods);
        }
        async void GetPack(StalkerPack p) { if (busy || !await AskFor("Add " + p.name + " to the headset?", p.text + "\n\nIt is " + Say.Mb(p.size) + " and comes from " + Stalker.Page(Stalker.Mods).Replace("https://", "") + ".", "Add", null)) return; Work(() => E.PutPack(p)); }
        async void Work(Func<Task<string>> f)
        {
            if (busy) return; busy = true; Show(); try { Tell(await f(), false); } catch (OperationCanceledException) { Tell("Stopped.", false); } catch (Exception x) { Tell(x.Message, true); } busy = false; shown = ""; Show(); if (at == ToolsId || at == OfficialId) Recheck(); Look();
        }
        static string Short(string s) { s = System.Text.RegularExpressions.Regex.Replace(s.Replace("\r", "").Replace("**", ""), @"[^\P{C}\n]", "").Trim(); return s.Length > 500 ? s.Substring(0, 500) + "…" : s; }
        async void Recheck()
        {
            if (checking) { recheck = true; return; } checking = true;
            do { recheck = false; bool o = at == OfficialId; Show(); try { if (o) official = await E.Official(); else checks = await E.CheckUp(); } catch (Exception x) { if (o) official = null; else checks = null; Tell(x.Message, true); } } while (recheck && (at == ToolsId || at == OfficialId) && !quitting); checking = false; Show();
        }

        // ---- questions
        public Task<bool> AskFor(string title, string text, string yes, string box)
        {
            if (answer != null) answer.TrySetResult(false); answer = new TaskCompletionSource<bool>(); F<TextBlock>("DTitle").Text = title; F<TextBlock>("DText").Text = text; F<Button>("DYes").Content = yes; var b = F<TextBox>("DBox"); b.Visibility = box != null ? Visibility.Visible : Visibility.Collapsed; b.Text = box ?? ""; Vis("Dialog", true); if (box != null) { b.Focus(); b.SelectAll(); } else F<Button>("DYes").Focus(); return answer.Task;
        }
        void Close(bool yes) { Vis("Dialog", false); var a = answer; answer = null; if (a != null) a.TrySetResult(yes); }
        void Closing(object o, CancelEventArgs a)
        {
            if (!quitting && E.C.background)
            {
                a.Cancel = true; W.Hide(); if (tray == null) { tray = new System.Windows.Forms.NotifyIcon { Text = "H3 Mod Loader", Visible = true }; using (var s = Assembly.GetExecutingAssembly().GetManifestResourceStream("icon.ico")) tray.Icon = new System.Drawing.Icon(s); var m = new System.Windows.Forms.ContextMenuStrip(); m.Items.Add("Open", null, (x, y) => Back()); m.Items.Add("Quit", null, (x, y) => { quitting = true; W.Close(); }); tray.ContextMenuStrip = m; tray.DoubleClick += (x, y) => Back(); }
                tray.Visible = true; return;
            }
            quitting = true; if (tray != null) tray.Dispose(); Rename(); E.Save(); E.Dispose(); Application.Current.Shutdown();
        }
        void Back() { W.Show(); W.WindowState = WindowState.Normal; W.Activate(); tray.Visible = false; }
        public void Wake() { D.BeginInvoke(new Action(() => { W.Show(); W.WindowState = WindowState.Normal; W.Activate(); })); }
    }
}
