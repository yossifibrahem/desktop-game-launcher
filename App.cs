using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Microsoft.Win32;

namespace LocalGameLauncher
{
    internal static class Program
    {
        private const int UseImmersiveDarkMode = 20;

        [DllImport("dwmapi.dll")]
        private static extern int DwmSetWindowAttribute(IntPtr window, int attribute, ref int value, int size);

        [STAThread]
        public static void Main()
        {
            using (Mutex instance = new Mutex(false, @"Local\LocalGameLauncher"))
            {
                try
                {
                    if (!instance.WaitOne(0))
                    {
                        MessageBox.Show("The game launcher is already open.", "Local Game Launcher");
                        return;
                    }
                }
                catch (AbandonedMutexException)
                {
                    // Windows granted ownership after the previous instance exited unexpectedly.
                }

                try
                {
                    Application application = new Application();
                    string directory = Path.Combine(
                        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                        "LocalGameLauncher");
                    LauncherWindow launcher = new LauncherWindow(new LibraryStore(directory));
                    application.Run(launcher.Window);
                }
                catch (Exception ex)
                {
                    MessageBox.Show("The game launcher couldn't open.\n\n" + ex.Message,
                        "Local Game Launcher", MessageBoxButton.OK, MessageBoxImage.Error);
                }
                finally
                {
                    instance.ReleaseMutex();
                }
            }
        }

        public static Window ReadWindow(string resource)
        {
            using (Stream stream = typeof(Program).Assembly.GetManifestResourceStream(resource))
            {
                Window window = (Window)XamlReader.Load(stream);
                window.SourceInitialized += (sender, args) =>
                {
                    int enabled = 1;
                    DwmSetWindowAttribute(new WindowInteropHelper(window).Handle,
                        UseImmersiveDarkMode, ref enabled, sizeof(int));
                };
                return window;
            }
        }

        public static ImageSource ReadArtwork()
        {
            using (Stream stream = typeof(Program).Assembly.GetManifestResourceStream("LibraryPortal.png"))
                return BitmapFrame.Create(stream, BitmapCreateOptions.None, BitmapCacheOption.OnLoad);
        }
    }

    internal sealed class LauncherWindow
    {
        private readonly LibraryStore store;
        private readonly ObservableCollection<GameItem> games;
        private readonly ICollectionView filteredGames;

        private readonly ListBox list;
        private readonly TextBox search;
        private readonly TextBlock searchHint;
        private readonly Button addButton;
        private readonly Button addFirstGame;
        private readonly TextBlock gameCount;
        private readonly TextBlock status;
        private readonly FrameworkElement empty;
        private readonly FrameworkElement libraryContent;
        private readonly FrameworkElement footer;
        private readonly FrameworkElement noMatches;
        private LauncherSettings settings;

        public LauncherWindow(LibraryStore store)
        {
            this.store = store;
            LibraryState state = store.Load();
            settings = state.Settings ?? new LauncherSettings();
            games = new ObservableCollection<GameItem>(state.Games.Select(entry => new GameItem(entry, store)));
            filteredGames = CollectionViewSource.GetDefaultView(games);
            filteredGames.SortDescriptions.Add(new SortDescription("Name", ListSortDirection.Ascending));

            Window = Program.ReadWindow("MainWindow.xaml");
            list = Find<ListBox>("Games");
            search = Find<TextBox>("Search");
            searchHint = Find<TextBlock>("SearchHint");
            addButton = Find<Button>("AddGame");
            addFirstGame = Find<Button>("AddFirstGame");
            gameCount = Find<TextBlock>("GameCount");
            status = Find<TextBlock>("Status");
            empty = Find<FrameworkElement>("Empty");
            libraryContent = Find<FrameworkElement>("LibraryContent");
            footer = Find<FrameworkElement>("Footer");
            noMatches = Find<FrameworkElement>("NoMatches");
            ((ImageBrush)Window.FindName("EmptyArtwork")).ImageSource = Program.ReadArtwork();

            filteredGames.Filter = item => MatchesSearch((GameItem)item);
            list.ItemsSource = filteredGames;
            ApplySettings();

            addButton.Click += (sender, args) => EditGame(null);
            addFirstGame.Click += (sender, args) => EditGame(null);
            Find<Button>("OpenSettings").Click += (sender, args) => ShowSettings();
            Window.CommandBindings.Add(new CommandBinding(ApplicationCommands.Open, OnInlinePlay));
            Window.CommandBindings.Add(new CommandBinding(ApplicationCommands.Properties, OnGameOptions));
            list.SelectionChanged += (sender, args) => RefreshLibrary();
            search.TextChanged += (sender, args) =>
            {
                filteredGames.Refresh();
                RefreshLibrary();
            };
            search.IsKeyboardFocusWithinChanged += (sender, args) => RefreshSearchHint();
            list.PreviewMouseLeftButtonDown += OnGameClick;
            list.PreviewKeyDown += OnGameKeyDown;
            Window.PreviewKeyDown += OnWindowKeyDown;
            Window.Loaded += (sender, args) =>
            {
                if (games.Count == 0)
                    addFirstGame.Focus();
                else
                    FocusGame(0);
            };
            RefreshLibrary();
        }

        public Window Window { get; private set; }

        private GameItem SelectedGame { get { return list.SelectedItem as GameItem; } }

        private T Find<T>(string name) where T : FrameworkElement
        {
            return (T)Window.FindName(name);
        }

        private bool MatchesSearch(GameItem game)
        {
            return game.Name.IndexOf(search.Text.Trim(), StringComparison.CurrentCultureIgnoreCase) >= 0;
        }

        private void RefreshSearchHint()
        {
            searchHint.Visibility = search.Text.Length == 0 && !search.IsKeyboardFocusWithin
                ? Visibility.Visible : Visibility.Collapsed;
        }

        private void RefreshLibrary()
        {
            bool hasGames = games.Count > 0;
            int count = list.Items.Count;
            gameCount.Text = search.Text.Trim().Length == 0
                ? count + (count == 1 ? " game" : " games")
                : count + (count == 1 ? " match" : " matches");
            status.Text = String.Empty;
            addButton.Visibility = libraryContent.Visibility = footer.Visibility = hasGames
                ? Visibility.Visible : Visibility.Collapsed;
            empty.Visibility = hasGames ? Visibility.Collapsed : Visibility.Visible;
            noMatches.Visibility = hasGames && count == 0 ? Visibility.Visible : Visibility.Collapsed;
            RefreshSearchHint();
        }

        private void ShowSettings()
        {
            Window dialog = Program.ReadWindow("SettingsWindow.xaml");
            dialog.Owner = Window;
            dialog.Resources.MergedDictionaries.Add(Window.Resources);
            RadioButton small = (RadioButton)dialog.FindName("SmallCovers");
            RadioButton medium = (RadioButton)dialog.FindName("MediumCovers");
            RadioButton large = (RadioButton)dialog.FindName("LargeCovers");
            RadioButton mint = (RadioButton)dialog.FindName("Mint");
            RadioButton violet = (RadioButton)dialog.FindName("Violet");
            RadioButton amber = (RadioButton)dialog.FindName("Amber");
            CheckBox minimize = (CheckBox)dialog.FindName("MinimizeOnLaunch");
            small.IsChecked = settings.CoverSize == CoverSize.Small;
            large.IsChecked = settings.CoverSize == CoverSize.Large;
            medium.IsChecked = small.IsChecked != true && large.IsChecked != true;
            violet.IsChecked = settings.AccentColor == AccentColor.Violet;
            amber.IsChecked = settings.AccentColor == AccentColor.Amber;
            mint.IsChecked = violet.IsChecked != true && amber.IsChecked != true;
            minimize.IsChecked = settings.MinimizeOnLaunch;

            ((Button)dialog.FindName("SaveSettings")).Click += (sender, args) =>
            {
                var updated = new LauncherSettings
                {
                    CoverSize = small.IsChecked == true ? CoverSize.Small :
                        large.IsChecked == true ? CoverSize.Large : CoverSize.Medium,
                    AccentColor = violet.IsChecked == true ? AccentColor.Violet :
                        amber.IsChecked == true ? AccentColor.Amber : AccentColor.Mint,
                    MinimizeOnLaunch = minimize.IsChecked == true
                };

                try
                {
                    store.Save(games.Select(game => game.Entry), updated);
                }
                catch (Exception ex)
                {
                    MessageBox.Show(dialog, "Couldn't save the settings.\n\n" + ex.Message, "Settings",
                        MessageBoxButton.OK, MessageBoxImage.Error);
                    return;
                }

                settings = updated;
                ApplySettings();
                dialog.DialogResult = true;
            };
            dialog.ShowDialog();
        }

        private void ApplySettings()
        {
            double width = settings.CoverSize == CoverSize.Small ? 132 :
                settings.CoverSize == CoverSize.Large ? 210 : 168;
            Color accent = settings.AccentColor == AccentColor.Violet ? Color.FromRgb(192, 172, 255) :
                settings.AccentColor == AccentColor.Amber ? Color.FromRgb(255, 202, 121) : Color.FromRgb(142, 243, 202);
            var brush = new SolidColorBrush(accent);
            brush.Freeze();
            Window.Resources["Accent"] = brush;
            Window.Resources["CoverWidth"] = width;
            Window.Resources["CoverHeight"] = width * 1.5;
            Window.Resources["TileWidth"] = width + 18;
            if (SelectedGame != null)
                list.ScrollIntoView(SelectedGame);
        }

        private void EditGame(GameItem existing)
        {
            GameEditor editor = new GameEditor(Window, existing == null ? null : existing.Entry,
                (entry, image) => SaveGame(existing, entry, image));
            if (editor.Show())
                FocusGame(list.SelectedIndex);
        }

        private string SaveGame(GameItem existing, GameEntry entry, string image)
        {
            if (games.Any(game => game != existing &&
                String.Equals(game.Entry.Executable, entry.Executable, StringComparison.OrdinalIgnoreCase)))
                return "This executable is already in your library.";

            string imported = null;
            if (image != null)
            {
                try
                {
                    imported = store.ImportCover(image);
                    entry.Cover = imported;
                }
                catch (Exception ex)
                {
                    return "Couldn't import the cover image. " + ex.Message;
                }
            }

            try
            {
                store.Save(games.Where(game => game != existing).Select(game => game.Entry)
                    .Concat(new[] { entry }), settings);
            }
            catch (Exception ex)
            {
                store.RemoveCover(imported);
                return "Couldn't save the game. " + ex.Message;
            }

            GameItem updated = new GameItem(entry, store);
            if (existing == null)
                games.Add(updated);
            else
            {
                games[games.IndexOf(existing)] = updated;
                if (existing.Entry.Cover != entry.Cover)
                    store.RemoveCover(existing.Entry.Cover);
            }

            if (!MatchesSearch(updated))
                search.Clear();
            list.SelectedItem = updated;
            list.ScrollIntoView(updated);
            RefreshLibrary();
            status.Text = existing == null ? "Game added to library" : "Game updated";
            return null;
        }

        private void RemoveGame(GameItem game)
        {
            if (MessageBox.Show(Window, "Remove “" + game.Name + "” from the library?",
                "Remove game", MessageBoxButton.YesNo, MessageBoxImage.Question,
                MessageBoxResult.No) != MessageBoxResult.Yes)
                return;

            try
            {
                store.Save(games.Where(item => item != game).Select(item => item.Entry), settings);
            }
            catch (Exception ex)
            {
                ShowError("Couldn't remove the game.", ex);
                return;
            }

            int index = list.SelectedIndex;
            games.Remove(game);
            store.RemoveCover(game.Entry.Cover);
            if (list.Items.Count > 0)
                list.SelectedIndex = Math.Min(index, list.Items.Count - 1);
            RefreshLibrary();
            status.Text = "Game removed from library";
            if (games.Count == 0)
                addFirstGame.Focus();
        }

        private void LaunchGame()
        {
            GameItem game = SelectedGame;
            if (game == null)
                return;

            try
            {
                GameLauncher.Start(game.Entry.Executable);
                status.Text = "Started " + game.Name;
                if (settings.MinimizeOnLaunch)
                    Window.WindowState = WindowState.Minimized;
            }
            catch (FileNotFoundException)
            {
                if (MessageBox.Show(Window,
                    "The game executable couldn't be found:\n\n" + game.Entry.Executable +
                    "\n\nWould you like to update its location?",
                    "Game executable missing", MessageBoxButton.YesNo, MessageBoxImage.Warning) == MessageBoxResult.Yes)
                    EditGame(game);
            }
            catch (Exception ex)
            {
                ShowError("Couldn't start " + game.Name + ".", ex);
            }
        }

        private void ShowError(string message, Exception error)
        {
            MessageBox.Show(Window, message + "\n\n" + error.Message, "Local Game Launcher",
                MessageBoxButton.OK, MessageBoxImage.Error);
        }

        private void OnGameClick(object sender, MouseButtonEventArgs args)
        {
            if (args.ClickCount != 2)
                return;

            DependencyObject source = args.OriginalSource as DependencyObject;
            ListBoxItem item = ItemsControl.ContainerFromElement(list, source) as ListBoxItem;
            if (item == null)
                return;

            args.Handled = true;
            for (DependencyObject element = source; element != null && element != item;)
            {
                // Action buttons handle their own clicks.
                if (element is ButtonBase)
                    return;

                element = element is Visual ? VisualTreeHelper.GetParent(element) : LogicalTreeHelper.GetParent(element);
            }

            list.SelectedItem = list.ItemContainerGenerator.ItemFromContainer(item);
            LaunchGame();
        }

        private void OnInlinePlay(object sender, ExecutedRoutedEventArgs args)
        {
            GameItem game = args.Parameter as GameItem;
            if (game == null)
                return;

            list.SelectedItem = game;
            LaunchGame();
            args.Handled = true;
        }

        private void OnGameOptions(object sender, ExecutedRoutedEventArgs args)
        {
            var game = args.Parameter as GameItem;
            var anchor = args.OriginalSource as Button;
            if (game == null || anchor == null)
                return;

            list.SelectedItem = game;
            var menu = new ContextMenu
            {
                PlacementTarget = anchor,
                Placement = PlacementMode.Bottom,
                Style = (Style)Window.Resources["GameMenu"],
                ItemContainerStyle = (Style)Window.Resources["GameMenuItem"]
            };
            var edit = new MenuItem { Header = "_Edit game" };
            var remove = new MenuItem { Header = "_Remove game" };
            edit.Click += (item, click) => EditGame(game);
            remove.Click += (item, click) => RemoveGame(game);
            menu.Items.Add(edit);
            menu.Items.Add(remove);
            menu.Closed += (popup, closed) =>
            {
                if (anchor.ContextMenu == menu)
                    anchor.ClearValue(FrameworkElement.ContextMenuProperty);
            };
            anchor.ContextMenu = menu;
            menu.IsOpen = true;
            args.Handled = true;
        }

        private void OnWindowKeyDown(object sender, KeyEventArgs args)
        {
            if (args.Key == Key.F && Keyboard.Modifiers == ModifierKeys.Control && search.IsVisible)
            {
                search.Focus();
                search.SelectAll();
                args.Handled = true;
            }
            else if (search.IsKeyboardFocusWithin && args.Key == Key.Down && list.Items.Count > 0)
            {
                FocusGame(Math.Max(list.SelectedIndex, 0));
                args.Handled = true;
            }
            else if (search.IsKeyboardFocusWithin && args.Key == Key.Escape && search.Text.Length > 0)
            {
                search.Clear();
                args.Handled = true;
            }
        }

        private void OnGameKeyDown(object sender, KeyEventArgs args)
        {
            if (list.Items.Count == 0 || Keyboard.Modifiers != ModifierKeys.None)
                return;

            if (args.Key == Key.Enter && args.OriginalSource is ButtonBase)
                return;

            if (args.Key == Key.Enter && SelectedGame != null)
            {
                if (!args.IsRepeat)
                    LaunchGame();
                args.Handled = true;
                return;
            }

            int index = list.SelectedIndex;
            int columns = 1;
            switch (args.Key)
            {
                case Key.Left: index--; break;
                case Key.Right: index++; break;
                case Key.Up: index -= ItemsPerRow(); break;
                case Key.Down:
                    columns = ItemsPerRow();
                    index += columns;
                    break;
                default: return;
            }

            if (list.SelectedIndex < 0)
                FocusGame(0);
            else if (index >= 0 && index < list.Items.Count)
                FocusGame(index);
            else if (args.Key == Key.Down &&
                list.SelectedIndex / columns < (list.Items.Count - 1) / columns)
                FocusGame(list.Items.Count - 1);
            args.Handled = true;
        }

        private int ItemsPerRow()
        {
            WrapPanel panel = FindPanel(list);
            return panel == null || Double.IsNaN(panel.ItemWidth) ? 1 :
                Math.Max(1, (int)(panel.ActualWidth / panel.ItemWidth));
        }

        private static WrapPanel FindPanel(DependencyObject parent)
        {
            for (int index = 0; index < VisualTreeHelper.GetChildrenCount(parent); index++)
            {
                DependencyObject child = VisualTreeHelper.GetChild(parent, index);
                WrapPanel panel = child as WrapPanel ?? FindPanel(child);
                if (panel != null)
                    return panel;
            }

            return null;
        }

        private void FocusGame(int index)
        {
            list.SelectedIndex = index;
            list.ScrollIntoView(list.SelectedItem);
            list.UpdateLayout();
            ListBoxItem item = list.ItemContainerGenerator.ContainerFromIndex(index) as ListBoxItem;
            if (item != null)
                item.Focus();
        }
    }

    internal sealed class GameEditor
    {
        private readonly Window window;
        private readonly TextBox executable;
        private readonly TextBox name;
        private readonly TextBlock coverLabel;
        private readonly TextBlock error;
        private readonly Button browseExecutable;
        private readonly Button clearCover;
        private readonly Func<GameEntry, string, string> save;
        private string retainedCover;
        private string newCover;

        public GameEditor(Window owner, GameEntry entry, Func<GameEntry, string, string> save)
        {
            this.save = save;
            window = Program.ReadWindow("GameDialog.xaml");
            window.Title = entry == null ? "Add game" : "Edit game";
            window.Owner = owner;
            window.Resources.MergedDictionaries.Add(owner.Resources);
            executable = (TextBox)window.FindName("Executable");
            name = (TextBox)window.FindName("GameName");
            coverLabel = (TextBlock)window.FindName("CoverLabel");
            error = (TextBlock)window.FindName("Error");
            browseExecutable = (Button)window.FindName("BrowseExecutable");
            clearCover = (Button)window.FindName("ClearCover");

            if (entry != null)
            {
                executable.Text = entry.Executable;
                name.Text = entry.Name;
                retainedCover = entry.Cover;
            }

            browseExecutable.Click += (sender, args) => ChooseExecutable();
            ((Button)window.FindName("BrowseCover")).Click += (sender, args) => ChooseCover();
            clearCover.Click += (sender, args) =>
            {
                newCover = retainedCover = null;
                UpdateCoverLabel();
                ClearError();
            };
            ((Button)window.FindName("SaveGame")).Click += (sender, args) => Save();
            window.Loaded += (sender, args) =>
            {
                if (entry == null || !File.Exists(executable.Text))
                    browseExecutable.Focus();
                else
                {
                    name.Focus();
                    name.SelectAll();
                }
            };
            UpdateCoverLabel();
        }

        public bool Show()
        {
            return window.ShowDialog() == true;
        }

        private void ChooseExecutable()
        {
            OpenFileDialog picker = new OpenFileDialog
            {
                Title = "Choose a game executable",
                Filter = "Windows executables (*.exe)|*.exe",
                CheckFileExists = true
            };
            if (File.Exists(executable.Text))
                picker.InitialDirectory = Path.GetDirectoryName(executable.Text);
            if (picker.ShowDialog(window) != true)
                return;

            executable.Text = picker.FileName;
            if (String.IsNullOrWhiteSpace(name.Text))
                name.Text = Path.GetFileNameWithoutExtension(picker.FileName);
            ClearError();
            name.Focus();
            name.SelectAll();
        }

        private void ChooseCover()
        {
            OpenFileDialog picker = new OpenFileDialog
            {
                Title = "Choose cover art",
                Filter = "PNG and JPEG images (*.png, *.jpg, *.jpeg)|*.png;*.jpg;*.jpeg",
                CheckFileExists = true
            };
            if (picker.ShowDialog(window) == true)
            {
                newCover = picker.FileName;
                UpdateCoverLabel();
                ClearError();
            }
        }

        private void UpdateCoverLabel()
        {
            coverLabel.Text = newCover != null ? Path.GetFileName(newCover)
                : retainedCover != null ? "Custom cover" : "Use game icon";
            coverLabel.ToolTip = coverLabel.Text;
            clearCover.IsEnabled = newCover != null || retainedCover != null;
        }

        private void Save()
        {
            string path = executable.Text;
            string displayName = name.Text.Trim();
            if (String.IsNullOrEmpty(path) || !File.Exists(path) ||
                !String.Equals(Path.GetExtension(path), ".exe", StringComparison.OrdinalIgnoreCase))
            {
                SetError("Choose an existing Windows game executable (.exe).");
                browseExecutable.Focus();
                return;
            }

            if (displayName.Length == 0)
            {
                SetError("Enter a display name for this game.");
                name.Focus();
                return;
            }

            string saveError = save(new GameEntry
            {
                Name = displayName,
                Executable = Path.GetFullPath(path),
                Cover = retainedCover
            }, newCover);
            if (saveError == null)
                window.DialogResult = true;
            else
                SetError(saveError);
        }

        private void SetError(string message)
        {
            error.Text = message;
            error.Visibility = Visibility.Visible;
        }

        private void ClearError()
        {
            error.Visibility = Visibility.Collapsed;
        }
    }
}
