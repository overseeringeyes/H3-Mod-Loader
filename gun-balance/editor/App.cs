// App.cs: the window
using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Media.Imaging;

[assembly: System.Reflection.AssemblyTitle("Gun Balance")]
[assembly: System.Reflection.AssemblyProduct("Gun Balance")]
[assembly: System.Reflection.AssemblyVersion("1.2.0.0")]
[assembly: System.Reflection.AssemblyFileVersion("1.2.0.0")]

namespace GunBalanceEditor
{
    /// <summary>The pictures of an item. They are read when a row comes into view, so the window opens just as fast.</summary>
    public partial class Item
    {
        ImageSource small; bool asked;
        public ImageSource Small { get { if (!asked && Picture != null) { asked = true; Load(); } return small; } }
        public ImageSource Large { get { try { return Picture == null ? null : Read(Picture, 0); } catch { return null; } } }
        public bool HasPic { get { return Picture != null; } } public string NoPic { get { return Picture == null ? "No picture" : ""; } }
        async void Load() { var f = Picture; try { small = await Task.Run(() => Read(f, 200)); var h = PropertyChanged; if (h != null) h(this, new PropertyChangedEventArgs("Small")); } catch { } }
        static ImageSource Read(string f, int wide) { var b = new BitmapImage(); using (var s = new MemoryStream(File_(f))) { b.BeginInit(); b.CacheOption = BitmapCacheOption.OnLoad; if (wide > 0) b.DecodePixelWidth = wide; b.StreamSource = s; b.EndInit(); } b.Freeze(); return b; }
        static byte[] File_(string f) { return System.IO.File.ReadAllBytes(f); }
    }

    class ByRank : System.Collections.IComparer { public int Compare(object a, object b) { return ((Item)a).Rank.CompareTo(((Item)b).Rank); } }

    public class App
    {
        public readonly Window W; public readonly DataGrid Grid; public readonly List<Item> Items = new List<Item>(); public readonly string Dir; Dictionary<string, object> rest = new Dictionary<string, object>(); ListCollectionView view; string by = "Pack"; bool down; bool unsaved, busy, filling; public Chance Chance = new Chance();
        public string File_ { get { return Path.Combine(Dir, "balance.json"); } }
        // what the list can be sorted by: field, name in "Sort by", and the two directions in words
        static readonly string[][] Orders = { new[] { "Pack", "Mod", "A to Z", "Z to A" }, new[] { "Name", "Name", "A to Z", "Z to A" }, new[] { "Money", "Money", "Cheapest first", "Most expensive first" }, new[] { "Meat", "Meat", "Least first", "Most first" }, new[] { "Mustard", "Mustard", "Least first", "Most first" }, new[] { "Metal", "Metal", "Least first", "Most first" }, new[] { "Recoil", "Recoil", "Least first", "Most first" }, new[] { "Accuracy", "Spread", "Most accurate first", "Least accurate first" }, new[] { "Rarity", "Found in levels", "Common first", "Rare first" }, new[] { "Level", "From level", "Lowest first", "Highest first" }, new[] { "Changed", "My changes", "Changed first", "Changed last" } };
        T F<T>(string n) where T : class { return W.FindName(n) as T; }

        public App(string dir)
        {
            Dir = dir; W = (Window)XamlReader.Parse(Book.Res("ui.xaml")); Grid = F<DataGrid>("Grid"); Book.LoadSuggested(Path.Combine(dir, "suggested-prices.json"));
            Grid.Columns.Add(new DataGridTemplateColumn { Header = "", Width = 118, MinWidth = 118, CanUserSort = false, CanUserResize = false, IsReadOnly = true, CellTemplate = (DataTemplate)W.FindResource("Pic"), CellStyle = (Style)W.FindResource("PicCell") });
            var name = new DataGridTemplateColumn { Header = "Name", Width = new DataGridLength(1, DataGridLengthUnitType.Star), MinWidth = 160, SortMemberPath = "Name", IsReadOnly = true, CellTemplate = (DataTemplate)XamlReader.Parse("<DataTemplate xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation'><TextBlock Text='{Binding Name}' TextTrimming='CharacterEllipsis' ToolTip='{Binding Name}'/></DataTemplate>") }; Grid.Columns.Add(name);
            Grid.Columns.Add(new DataGridTextColumn { Header = "Mod", Binding = new Binding("Pack") { Mode = BindingMode.OneWay }, IsReadOnly = true, Width = 190, MinWidth = 90, SortMemberPath = "Pack", ElementStyle = Text(null, true) });
            Col("Meat", "Meat", 74, "What it costs in the item spawner"); Col("Mustard", "Mustard", 82, "What it costs in the item spawner"); Col("Metal", "Metal", 74, "What it costs in the item spawner"); Col("Money", "Money", 78, "What it costs in shops");
            Col("Recoil", "Recoil", 74, "1 = normal, 2 = double, 0.5 = half"); Col("Accuracy", "Spread", 78, "Smaller = more accurate (MOA). Shotguns: empty = the game decides");
            Grid.Columns.Add(new DataGridComboBoxColumn { Header = Tip("Found in levels", "How rarely it turns up in levels. normal = the mod decides"), ItemsSource = Book.Rarities, SelectedItemBinding = new Binding("Rarity") { UpdateSourceTrigger = UpdateSourceTrigger.PropertyChanged }, Width = 130, MinWidth = 120, ElementStyle = Text2(), CellStyle = Cell("CRarity"), SortMemberPath = "Rarity" });
            Col("Level", "From level", 98, "Doesn't turn up before this level. 0 = from the start");
            view = (ListCollectionView)CollectionViewSource.GetDefaultView(Items); view.Filter = Show; view.CustomSort = new ByRank(); Grid.ItemsSource = view;
            var sort = F<ComboBox>("SortBy"); foreach (var o in Orders) sort.Items.Add(o[1]); sort.SelectedIndex = 0; sort.SelectionChanged += (s, e) => { var k = Orders[sort.SelectedIndex][0]; if (k != by) Order(k, false); }; Click("Way", () => Order(by, !down));
            Grid.Sorting += (s, e) => { e.Handled = true; var k = e.Column.SortMemberPath; Order(k, k == by && !down); };
            foreach (var k in new[] { "KGun", "KMag", "KPart", "KAll" }) F<RadioButton>(k).Checked += (s, e) => Refresh(); F<TextBox>("Search").TextChanged += (s, e) => { F<TextBlock>("Hint").Visibility = F<TextBox>("Search").Text == "" ? Visibility.Visible : Visibility.Hidden; Refresh(); };
            foreach (var k in new[] { "One", "Two" }) { var b = F<TextBox>(k); b.TextChanged += (s, e) => { if (!filling) { unsaved = true; Left(); } }; b.LostKeyboardFocus += (s, e) => { string x = ReadChance(); if (x != null) Say(x, true); else ShowChance(); }; }
            foreach (var k in new[] { "InLevels", "InSpawner" }) F<CheckBox>(k).Click += (s, e) => { unsaved = true; ReadChance(); };
            Grid.SelectionChanged += (s, e) => Count(); Item.Touched = () => { unsaved = true; }; W.DragOver += (s, e) => { e.Effects = e.Data.GetDataPresent(DataFormats.FileDrop) ? DragDropEffects.Copy : DragDropEffects.None; e.Handled = true; }; W.AllowDrop = true; W.Drop += (s, e) => { var f = e.Data.GetData(DataFormats.FileDrop) as string[]; if (f != null) Open(f); };
            Click("Sug", () => { int n = 0; foreach (var i in Target()) { object m; if (Book.Suggested.TryGetValue(i.Id, out m)) { i.Suggest(Convert.ToInt32(m)); n++; } } Refresh(); Say(n == 0 ? "No suggested prices for these. They keep the price they have." : "Suggested prices filled in for " + n + ". Change what you like, then press Save or Put on headset."); });
            Click("Down", () => { foreach (var i in Target()) i.Scale(0.9); Refresh(); }); Click("Up", () => { foreach (var i in Target()) i.Scale(1.1); Refresh(); }); Click("Res", () => { foreach (var i in Target()) i.Reset(); Refresh(); });
            Click("SaveB", () => Save()); Click("Send", () => { var t = SendNow(); }); Click("Add", () => { var d = new Microsoft.Win32.OpenFileDialog { Filter = "H3VR2 mods|*.mustard", Multiselect = true, Title = "Pick .mustard files" }; if (d.ShowDialog(W) == true) Open(d.FileNames); });
            W.PreviewKeyDown += (s, e) => { if (e.Key == Key.S && Keyboard.Modifiers == ModifierKeys.Control) { Commit(); Save(); e.Handled = true; } };
            W.Closing += (s, e) => { Commit(); if (!unsaved) return; var a = MessageBox.Show(W, "Save your changes first?", "Gun Balance", MessageBoxButton.YesNoCancel); if (a == MessageBoxResult.Cancel || a == MessageBoxResult.Yes && !Save()) e.Cancel = true; };
            Open(Directory.GetFiles(dir, "*.mustard").OrderBy(x => x).ToArray(), true); foreach (var l in Others()) if (File.Exists(l)) Open(new[] { l }, true); if (Library != null) Open(Directory.GetFiles(Library, "*.mustard", SearchOption.AllDirectories).OrderBy(x => x).ToArray(), true); Start();
        }

        void Start() { rest = Book.Load(File_, Items); Chance = Book.LoadChance(File_); ShowChance(); foreach (var i in Items) i.Tell(); unsaved = false; Order(by, down); Say(Items.Count == 0 ? "No mods here yet. Press Add other mods, or drop .mustard files on this window." : "Double-click a number to change it. Your changes are yellow. Empty = back to the original."); }
        /// <summary>The loader's library (one folder per gun), when this program lies in Tools\\Gun Balance next to it.</summary>
        string Library { get { var d = Path.GetFullPath(Path.Combine(Dir, "..", "..", "Library")); return Directory.Exists(d) ? d : null; } }
        string Shelf(string f) { if (Library == null || !f.StartsWith(Library + "\\", StringComparison.OrdinalIgnoreCase)) return null; var s = f.Substring(Library.Length + 1).Split('\\'); return s.Length > 3 ? s[0] + ": " + s[1] : s[0]; }
        string List_ { get { return Path.Combine(Dir, "balance-mods.txt"); } } IEnumerable<string> Others() { return File.Exists(List_) ? File.ReadAllLines(List_).Where(x => x.Trim() != "") : new string[0]; }

        public void Open(string[] files, bool first = false)
        {
            var bad = new List<string>(); int n = 0;
            foreach (var f in files.Where(x => x.EndsWith(".mustard", StringComparison.OrdinalIgnoreCase)))
            {
                if (Items.Any(x => string.Equals(x.File, f, StringComparison.OrdinalIgnoreCase))) continue;
                try { var l = Book.Read(f); var on = Shelf(f); if (on != null) { l.RemoveAll(x => Items.Any(y => y.Key == x.Key)); foreach (var x in l) x.Pack = on; if (l.Count == 0) continue; } if (l.Count == 0) { bad.Add(Path.GetFileName(f) + " has no guns or parts in it"); continue; } Items.AddRange(l); n += l.Count; if (!first) { rest = Book.Load(File_, l); foreach (var o in Items.Where(x => !l.Contains(x))) rest.Remove(o.Key); if (!string.Equals(Path.GetDirectoryName(f), Dir, StringComparison.OrdinalIgnoreCase)) File.AppendAllText(List_, f + "\r\n"); } }
                catch (Exception e) { bad.Add(Path.GetFileName(f) + " can't be read: " + e.Message); }
            }
            Refresh(); if (!first || bad.Count > 0) Say((n > 0 ? n + " items added. " : "") + string.Join(". ", bad));
        }

        bool Show(object o) { var i = (Item)o; var t = F<TextBox>("Search").Text.Trim(); if (t != "" && (i.Name + " " + i.Pack + " " + i.Group).IndexOf(t, StringComparison.OrdinalIgnoreCase) < 0) return false; return F<RadioButton>("KAll").IsChecked == true || i.Kind == (F<RadioButton>("KGun").IsChecked == true ? "Gun" : F<RadioButton>("KMag").IsChecked == true ? "Magazine" : "Part or sight"); }
        void Commit() { if (!Grid.CommitEdit(DataGridEditingUnit.Row, true)) { Grid.CancelEdit(DataGridEditingUnit.Cell); Grid.CancelEdit(DataGridEditingUnit.Row); } }
        /// <summary>Puts the rows in order and shows which. A row that is being changed keeps its place until the next time.</summary>
        void Refresh() { if (view == null) return; Commit(); Item.Sort(Items, by, down); view.Refresh(); F<Button>("Sug").Visibility = view.OfType<Item>().Any(i => Book.Suggested.ContainsKey(i.Id)) ? Visibility.Visible : Visibility.Collapsed; Count(); }
        public void Order(string k, bool z)
        {
            int n = Array.FindIndex(Orders, o => o[0] == k); if (n < 0) return; by = k; down = z; F<ComboBox>("SortBy").SelectedIndex = n; F<Button>("Way").Content = Orders[n][z ? 3 : 2];
            foreach (var c in Grid.Columns) c.SortDirection = c.SortMemberPath == k ? z ? ListSortDirection.Descending : ListSortDirection.Ascending : (ListSortDirection?)null; Refresh(); if (view.Count > 0) Grid.ScrollIntoView(view.GetItemAt(0));
        }
        List<Item> Target() { Commit(); var s = Grid.SelectedItems.OfType<Item>().ToList(); return s.Count > 0 ? s : view.OfType<Item>().ToList(); }
        void Count() { int s = Grid.SelectedItems.Count, a = view.OfType<object>().Count(); F<TextBlock>("Picked").Text = s > 0 ? "For the " + s + " selected:" : "For all " + a + " shown:"; }
        public void Say(string s, bool bad = false) { var t = F<TextBlock>("Note"); t.Text = s; t.Foreground = new SolidColorBrush(bad ? Color.FromRgb(0xF0, 0x8A, 0x70) : Color.FromRgb(0xE8, 0xE6, 0xE1)); }
        void Click(string n, Action a) { F<Button>(n).Click += (s, e) => { try { a(); } catch (Exception x) { Say(x.Message, true); } }; }

        void ShowChance() { filling = true; F<TextBox>("One").Text = Num(Chance.One); F<TextBox>("Two").Text = Num(Chance.Two); F<CheckBox>("InLevels").IsChecked = Chance.Loot; F<CheckBox>("InSpawner").IsChecked = Chance.Spawner; filling = false; Left(); }
        static string Num(double d) { return d.ToString("0.##", System.Globalization.CultureInfo.InvariantCulture); }
        static bool Get(string s, out double d) { return double.TryParse(s.Trim().TrimEnd('%').Trim().Replace(',', '.'), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out d) && d >= 0 && d <= 100; }
        void Left() { double a, b; F<TextBlock>("Rest").Text = Get(F<TextBox>("One").Text, out a) && Get(F<TextBox>("Two").Text, out b) && a + b <= 100 ? "The other " + Num(100 - a - b) + "% come bare" : ""; }
        /// <summary>null when the chances are fine, otherwise what is wrong. Then the old ones stay.</summary>
        string ReadChance()
        {
            double a, b; if (!Get(F<TextBox>("One").Text, out a) || !Get(F<TextBox>("Two").Text, out b)) return "The attachment chance has to be a number from 0 to 100."; if (a + b > 100) return "One attachment and two attachments can't be more than 100% together.";
            Chance = new Chance { One = a, Two = b, Loot = F<CheckBox>("InLevels").IsChecked == true, Spawner = F<CheckBox>("InSpawner").IsChecked == true }; return null;
        }

        public bool Save() { try { Commit(); var wrong = ReadChance(); if (wrong != null) { Say("Not saved. " + wrong, true); return false; } int n = Book.Save(File_, Items, rest, Chance); unsaved = false; Say("Saved: " + n + " changed."); return true; } catch (Exception e) { Say("Not saved: " + e.Message, true); return false; } }
        public async Task SendNow() { if (busy || !Save()) return; busy = true; F<Button>("Send").IsEnabled = false; Say("Copying to the headset..."); try { Say(await Task.Run(() => Quest.Put(Path.Combine(Dir, "GunBalance.dll"), File_))); } catch (Exception e) { Say(e.Message, true); } busy = false; F<Button>("Send").IsEnabled = true; }

        static object Tip(string s, string tip) { return new TextBlock { Text = s, ToolTip = tip }; }
        static Style Text(string changed, bool dim = false) { var s = new Style(typeof(TextBlock)); s.Setters.Add(new Setter(TextBlock.TextTrimmingProperty, TextTrimming.CharacterEllipsis)); if (dim) s.Setters.Add(new Setter(TextBlock.ForegroundProperty, new SolidColorBrush(Color.FromRgb(0xA3, 0xA1, 0x9B)))); if (changed != null) s.Setters.Add(new Setter(TextBlock.TextAlignmentProperty, TextAlignment.Right)); return s; }
        static Style Text2() { var s = new Style(typeof(ComboBox)); s.Setters.Add(new Setter(Control.TemplateProperty, (ControlTemplate)XamlReader.Parse("<ControlTemplate xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation' TargetType='ComboBox'><TextBlock Text='{Binding Rarity}'/></ControlTemplate>"))); return s; }
        static Style Cell(string changed) { var s = new Style(typeof(DataGridCell), (Style)null); foreach (var x in ((Style)Shell.FindResource(typeof(DataGridCell))).Setters) s.Setters.Add(x); var b = (Style)Shell.FindResource(typeof(DataGridCell)); foreach (var t in b.Triggers) s.Triggers.Add(t); var d = new DataTrigger { Binding = new Binding(changed), Value = true }; d.Setters.Add(new Setter(Control.ForegroundProperty, new SolidColorBrush(Color.FromRgb(0xE8, 0xB9, 0x3A)))); d.Setters.Add(new Setter(Control.FontWeightProperty, FontWeights.SemiBold)); s.Triggers.Add(d); return s; }
        static Window shell; static Window Shell { get { return shell ?? (shell = (Window)XamlReader.Parse(Book.Res("ui.xaml"))); } }
        void Col(string path, string head, double w, string tip)
        {
            var edit = new Style(typeof(TextBox)); edit.Setters.Add(new Setter(Control.BackgroundProperty, new SolidColorBrush(Color.FromRgb(0x14, 0x15, 0x17)))); edit.Setters.Add(new Setter(Control.ForegroundProperty, Brushes.White)); edit.Setters.Add(new Setter(TextBox.CaretBrushProperty, Brushes.White)); edit.Setters.Add(new Setter(Control.BorderThicknessProperty, new Thickness(0))); edit.Setters.Add(new Setter(TextBox.TextAlignmentProperty, TextAlignment.Right)); edit.Setters.Add(new Setter(Control.PaddingProperty, new Thickness(0)));
            var b = new Binding(path) { UpdateSourceTrigger = UpdateSourceTrigger.LostFocus }; b.ValidationRules.Add(new ExceptionValidationRule());
            Grid.Columns.Add(new DataGridTextColumn { Header = Tip(head, tip), Binding = b, Width = w, MinWidth = w - 8, ElementStyle = Text(path), EditingElementStyle = edit, CellStyle = Cell("C" + path), SortMemberPath = path });
        }
    }

    public static class Program
    {
        [STAThread] public static void Main() { try { try { File.Delete(System.Reflection.Assembly.GetExecutingAssembly().Location + ".old"); } catch { } var a = new App(AppDomain.CurrentDomain.BaseDirectory.TrimEnd('\\')); new Application { ShutdownMode = ShutdownMode.OnMainWindowClose }.Run(a.W); } catch (Exception e) { MessageBox.Show(e.Message, "Gun Balance"); } }
    }
}
