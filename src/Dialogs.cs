using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Markup;

namespace ClipboardPlusPlus
{
    public sealed partial class MainController
    {
        private Window NewDialog(string title, int width, int height, Window owner = null)
        {
            var dialog = new Window { Title = title, Owner = owner ?? window, Icon = window.Icon, Width = width, Height = height, WindowStartupLocation = WindowStartupLocation.CenterOwner, WindowStyle = WindowStyle.None, AllowsTransparency = true, Background = Brushes.Transparent, FontFamily = window.FontFamily, FontSize = 13, Foreground = Color("#2B241E"), ResizeMode = ResizeMode.NoResize, Style = (Style)app.Resources["DialogWindow"], UseLayoutRounding = true, SnapsToDevicePixels = true, ShowInTaskbar = false };
            dialog.Resources.MergedDictionaries.Add(window.Resources);
            dialog.Resources[typeof(Button)] = app.Resources["DialogButton"];
            dialog.Loaded += delegate
            {
                ClipPopupSurface((FrameworkElement)dialog.Template.FindName("DialogSurface", dialog));
                var titleBar = (Border)dialog.Template.FindName("DialogTitleBar", dialog);
                titleBar.MouseLeftButtonDown += delegate(object sender, MouseButtonEventArgs e)
                {
                    if (FindAncestor<Button>(e.OriginalSource as DependencyObject) != null || e.LeftButton != MouseButtonState.Pressed) return;
                    if (e.ClickCount == 2 && (dialog.ResizeMode == ResizeMode.CanResize || dialog.ResizeMode == ResizeMode.CanResizeWithGrip))
                        dialog.WindowState = dialog.WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized;
                    else dialog.DragMove();
                };
            };
            dialog.CommandBindings.Add(new CommandBinding(SystemCommands.CloseWindowCommand, delegate { dialog.Close(); }));
            return dialog;
        }
        private static void ClipPopupSurface(FrameworkElement surface)
        {
            Action update = () => surface.Clip = new RectangleGeometry(new Rect(0, 0, surface.ActualWidth, surface.ActualHeight), 8, 8);
            surface.SizeChanged += delegate { update(); }; update();
        }
        private bool ShowNotice(Window owner, string message, string title, bool confirmation = false, string action = "确定")
        {
            var dialog = NewDialog(title, 450, 240, owner);
            dialog.SizeToContent = SizeToContent.Height; dialog.MinHeight = 200; dialog.MaxHeight = SystemParameters.WorkArea.Height - 40;
            NameScope.SetNameScope(dialog, new NameScope());
            var layout = new StackPanel { Margin = new Thickness(24) };
            var text = new TextBlock { Text = message, TextWrapping = TextWrapping.Wrap, FontSize = 13, Foreground = Color("#5F554B"), LineHeight = 22 };
            layout.Children.Add(new ScrollViewer { Content = text, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled, MaxHeight = 260 });
            var actions = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 24, 0, 0) };
            if (confirmation)
            {
                var cancel = new Button { Content = "取消", IsCancel = true, IsDefault = true, Margin = new Thickness(0, 0, 8, 0) };
                cancel.Click += delegate { dialog.DialogResult = false; }; dialog.RegisterName("NoticeCancelButton", cancel); actions.Children.Add(cancel);
            }
            var accept = new Button { Content = action, IsDefault = !confirmation, MinWidth = 72, Foreground = Brushes.White, Background = Color(confirmation ? "#B83A2E" : "#C8602F") };
            accept.Click += delegate { dialog.DialogResult = true; }; dialog.RegisterName("NoticeAcceptButton", accept); actions.Children.Add(accept);
            layout.Children.Add(actions); dialog.Content = layout;
            dialog.PreviewKeyDown += delegate(object sender, KeyEventArgs e) { if (e.Key == Key.Escape) { dialog.Close(); e.Handled = true; } };
            return dialog.ShowDialog() == true;
        }
        private void EditNote()
        {
            var entry = Selected; if (entry == null) return;
            var dialog = NewDialog(entry.HasNote ? "编辑备注" : "添加备注", 500, 350);
            NameScope.SetNameScope(dialog, new NameScope());
            var layout = new Grid { Margin = new Thickness(24) };
            layout.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            layout.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
            layout.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            layout.Children.Add(new TextBlock { Text = entry.Title, TextTrimming = TextTrimming.CharacterEllipsis, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 0, 0, 16) });
            var editor = new TextBox { Text = entry.Note ?? "", AcceptsReturn = true, TextWrapping = TextWrapping.Wrap, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, MaxLength = 2000, Padding = new Thickness(10), BorderBrush = Color("#E2C989"), BorderThickness = new Thickness(1), Background = Brushes.White };
            System.Windows.Automation.AutomationProperties.SetName(editor, "备注内容");
            dialog.RegisterName("NoteEditor", editor); Grid.SetRow(editor, 1); layout.Children.Add(editor);
            var footer = new Grid { Margin = new Thickness(0, 18, 0, 0) };
            footer.Children.Add(new TextBlock { Text = "最多 2000 字 · 留空可删除备注", FontSize = 11, Foreground = Color("#968A7C"), VerticalAlignment = VerticalAlignment.Center });
            var actions = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
            var cancel = new Button { Content = "取消", IsCancel = true, Padding = new Thickness(14, 8, 14, 8), Margin = new Thickness(0, 0, 8, 0) };
            var save = new Button { Content = "保存", IsDefault = true, Background = Color("#C8602F"), Foreground = Brushes.White, Padding = new Thickness(18, 8, 18, 8) };
            dialog.RegisterName("NoteSaveButton", save); dialog.RegisterName("NoteCancelButton", cancel);
            cancel.Click += delegate { dialog.Close(); };
            save.Click += delegate
            {
                if (!entries.Contains(entry)) { dialog.Close(); return; }
                int index = list.SelectedIndex;
                entry.Note = editor.Text.Trim(); entry.Refresh(); TrimEntries(); view.Refresh();
                if (Selected == null && list.Items.Count > 0) list.SelectedIndex = Math.Max(0, Math.Min(index, list.Items.Count - 1));
                RefreshUi(); RefreshDetails(); QueueSave(); dialog.Close(); Toast(entry.HasNote ? "备注已保存" : "备注已删除");
            };
            actions.Children.Add(cancel); actions.Children.Add(save); footer.Children.Add(actions);
            Grid.SetRow(footer, 2); layout.Children.Add(footer); dialog.Content = layout;
            dialog.Loaded += delegate { editor.Focus(); editor.CaretIndex = editor.Text.Length; };
            dialog.PreviewKeyDown += delegate(object sender, KeyEventArgs e) { if (e.Key == Key.Escape) { dialog.Close(); e.Handled = true; } };
            dialog.ShowDialog();
        }
        private bool imagePreviewPending;
        private async void PreviewImage()
        {
            var entry = Selected; if (entry == null || entry.Category != "Image" || imagePreviewPending) return;
            imagePreviewPending = true;
            try
            {
                var preview = await ImageCache.Read(entry, 0);
                if (exitRequested || !window.IsVisible || Selected != entry) return;
                if (preview == null) { Toast("图片文件已丢失或无法读取"); return; }
                var bitmap = preview.Bitmap;
                int width = bitmap.PixelWidth, height = bitmap.PixelHeight;
                var dialog = NewDialog("快速查看 · " + preview.Dimensions, 880, 630);
                dialog.ResizeMode = ResizeMode.CanResize; dialog.MinWidth = 500; dialog.MinHeight = 350;
                dialog.SourceInitialized += delegate
                {
                    HwndSource.FromHwnd(new WindowInteropHelper(dialog).Handle).AddHook(Native.MaximizeToWorkArea);
                    dialog.WindowState = WindowState.Maximized;
                };
                dialog.Resources["DialogSurfaceBrush"] = Color("#2A241F");
                dialog.Resources["ScrollThumbBrush"] = Color("#4DFFF8EC"); dialog.Resources["ScrollThumbHoverBrush"] = Color("#8CFFF8EC");
                var layout = new Grid(); layout.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) }); layout.RowDefinitions.Add(new RowDefinition { Height = new GridLength(52) });
                var image = new Image { Source = bitmap, Width = width, Height = height, Stretch = Stretch.Fill, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
                image.Cursor = Cursors.Hand; image.ToolTip = "拖动到桌面或文件夹保存图片";
                EnableImageDrag(image, () => entry, null);
                double scale = Math.Min(1, Math.Min(820.0 / width, 520.0 / height));
                var transform = new ScaleTransform(scale, scale); image.LayoutTransform = transform;
                var scroll = new ScrollViewer { Content = image, HorizontalScrollBarVisibility = ScrollBarVisibility.Auto, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Margin = new Thickness(20) };
                layout.Children.Add(scroll);
                var toolbar = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
                var minus = new Button { Content = "−", Background = Brushes.Transparent, Foreground = Brushes.White, FontSize = 18, Width = 38 };
                var plus = new Button { Content = "+", Background = Brushes.Transparent, Foreground = Brushes.White, FontSize = 18, Width = 38 };
                var label = new TextBlock { Text = (scale * 100).ToString("0") + "%", Foreground = Color("#D8CCBB"), Width = 60, VerticalAlignment = VerticalAlignment.Center, TextAlignment = TextAlignment.Center };
                Action<double> zoom = factor => { double value = Math.Max(0.05, Math.Min(4, factor)); transform.ScaleX = transform.ScaleY = value; label.Text = (value * 100).ToString("0") + "%"; };
                minus.Click += delegate { zoom(transform.ScaleX / 1.2); }; plus.Click += delegate { zoom(transform.ScaleX * 1.2); };
                var fit = new Button { Content = "适应窗口", Background = Brushes.Transparent, Foreground = Color("#E5DACB"), Margin = new Thickness(15, 0, 0, 0) };
                fit.Click += delegate { zoom(Math.Min(1, Math.Min(Math.Max(10, scroll.ViewportWidth - 20) / width, Math.Max(10, scroll.ViewportHeight - 20) / height))); };
                dialog.Loaded += delegate { dialog.UpdateLayout(); zoom(Math.Min(1, Math.Min(Math.Max(10, scroll.ViewportWidth - 20) / width, Math.Max(10, scroll.ViewportHeight - 20) / height))); };
                var actual = new Button { Content = "100%", Background = Brushes.Transparent, Foreground = Color("#E5DACB") }; actual.Click += delegate { zoom(1); };
                toolbar.Children.Add(minus); toolbar.Children.Add(label); toolbar.Children.Add(plus); toolbar.Children.Add(fit); toolbar.Children.Add(actual);
                Grid.SetRow(toolbar, 1); layout.Children.Add(toolbar);
                dialog.PreviewMouseWheel += delegate(object sender, MouseWheelEventArgs e) { zoom(transform.ScaleX * (e.Delta > 0 ? 1.15 : 1 / 1.15)); e.Handled = true; };
                dialog.PreviewKeyDown += delegate(object sender, KeyEventArgs e) { if (e.Key == Key.Escape || e.Key == Key.Space) { dialog.Close(); e.Handled = true; } };
                dialog.Content = layout; dialog.ShowDialog(); image.Source = null;
            }
            finally { imagePreviewPending = false; QueueGallerySelection(); }
        }
        private Window recordingSettings;
        private void RefreshRecordingSettings(long bytes)
        {
            if (recordingSettings == null) return;
            var toggle = GetSettingsButton(recordingSettings, "SettingsRecordButton");
            toggle.Content = state.Paused ? "恢复记录" : "暂停记录";
            toggle.IsEnabled = preview || recording;
            string status = state.Paused ? "已暂停" : preview ? "预览模式" : recording ? "正在记录" : "监听未启动";
            ((TextBlock)recordingSettings.FindName("SettingsRecordSummary")).Text = status + " · " + entries.Count + " 条 · " + ClipEntry.FormatBytes(bytes);
        }

        private void ShowSettings()
        {
            var dialog = UiLoader.Load("SettingsWindow.xaml");
            dialog.Owner = window; dialog.Icon = window.Icon;
            dialog.Loaded += delegate { ClipPopupSurface((FrameworkElement)dialog.FindName("SettingsSurface")); };
            GetSettingsButton(dialog, "SettingsCloseButton").Click += delegate { dialog.Close(); };
            GetSettingsButton(dialog, "SettingsCancelButton").Click += delegate { dialog.Close(); };
            ((Grid)dialog.FindName("SettingsTitleBar")).MouseLeftButtonDown += delegate(object sender, MouseButtonEventArgs e)
            {
                if (FindAncestor<Button>(e.OriginalSource as DependencyObject) == null && e.LeftButton == MouseButtonState.Pressed) dialog.DragMove();
            };
            uint selectedModifiers = hotkey.Modifiers, selectedKey = hotkey.Key;
            var shortcut = (TextBox)dialog.FindName("SettingsShortcut"); shortcut.Text = hotkey.Label;
            shortcut.PreviewKeyDown += delegate(object sender, KeyEventArgs e)
            {
                if (e.Key == Key.Escape) { dialog.Close(); e.Handled = true; return; }
                if (e.Key == Key.Tab && (Keyboard.Modifiers & (ModifierKeys.Control | ModifierKeys.Alt | ModifierKeys.Windows)) == 0) return;
                e.Handled = true; Key pressed = e.Key == System.Windows.Input.Key.System ? e.SystemKey : e.Key;
                uint modifiers = 0;
                if ((Keyboard.Modifiers & ModifierKeys.Control) != 0) modifiers |= 2;
                if ((Keyboard.Modifiers & ModifierKeys.Alt) != 0) modifiers |= 1;
                if ((Keyboard.Modifiers & ModifierKeys.Shift) != 0) modifiers |= 4;
                if ((Keyboard.Modifiers & ModifierKeys.Windows) != 0) modifiers |= 8;
                uint key = (uint)KeyInterop.VirtualKeyFromKey(pressed);
                if (HotkeySettings.Valid(modifiers, key)) { selectedModifiers = modifiers; selectedKey = key; shortcut.Text = new HotkeySettings { Modifiers = modifiers, Key = key }.Label; }
            };
            var items = (TextBox)dialog.FindName("SettingsMaxItems"); items.Text = state.MaxItems.ToString();
            var budget = (TextBox)dialog.FindName("SettingsMaxMegabytes"); budget.Text = state.MaxMegabytes.ToString();
            var imageHoverOption = (CheckBox)dialog.FindName("SettingsImageHover"); imageHoverOption.IsChecked = hotkey.ImageHoverEnabled;
            var startupOption = (CheckBox)dialog.FindName("SettingsAutoStart");
            AutoStart startup = null; bool originalStartup = false;
            if (preview) startupOption.IsEnabled = false;
            else
            {
                try
                {
                    startup = new AutoStart(Assembly.GetExecutingAssembly().Location, Store.Root);
                    originalStartup = startup.IsEnabled; startupOption.IsChecked = originalStartup;
                }
                catch (Exception ex)
                {
                    startupOption.IsEnabled = false;
                    var startupError = (TextBlock)dialog.FindName("SettingsAutoStartError");
                    startupError.Text = "无法读取开机自启：" + ex.Message; startupError.Visibility = Visibility.Visible;
                }
            }
            var folder = GetSettingsButton(dialog, "SettingsFolderButton"); folder.ToolTip = Store.Root;
            folder.Click += delegate { try { Process.Start(new ProcessStartInfo("explorer.exe", "\"" + Store.Root + "\"") { UseShellExecute = true }); } catch (Exception ex) { ShowNotice(dialog, ex.Message, "无法打开"); } };
            GetSettingsButton(dialog, "SettingsExitButton").Click += delegate { dialog.Close(); Exit(); };
            var save = GetSettingsButton(dialog, "SettingsSaveButton");
            save.Click += delegate
            {
                int count, mb;
                if (!int.TryParse(items.Text, out count) || count < 50 || count > 5000 || !int.TryParse(budget.Text, out mb) || mb < 20 || mb > 2048) { ShowNotice(dialog, "请填写范围内的整数。", "检查设置"); return; }
                try
                {
                    if ((selectedModifiers != hotkey.Modifiers || selectedKey != hotkey.Key) && !ApplyHotkey(selectedModifiers, selectedKey)) { ShowNotice(dialog, "此组合键已被其他程序占用，请换一个。原快捷键仍保留。", "快捷键冲突"); return; }
                }
                catch (Exception ex) { ShowNotice(dialog, "快捷键保存失败：" + ex.Message, "无法保存"); return; }
                bool originalImageHover = hotkey.ImageHoverEnabled;
                try
                {
                    hotkey.MaxItems = count; hotkey.MaxMegabytes = mb;
                    hotkey.ImageHoverEnabled = imageHoverOption.IsChecked == true; hotkey.Save(Store.Root);
                    if (agentUi) AgentBridge.Notify(AgentBridge.Reload);
                }
                catch (Exception ex) { hotkey.ImageHoverEnabled = originalImageHover; ShowNotice(dialog, "设置保存失败：" + ex.Message, "无法保存"); return; }
                if (!hotkey.ImageHoverEnabled) EndImageHover();
                state.MaxItems = count; state.MaxMegabytes = mb; TrimEntries(); QueueSave(); RefreshUi();
                try
                {
                    // An unchanged checkbox must not repair or recreate an external startup item.
                    bool requestedStartup = startupOption.IsChecked == true;
                    if (startupOption.IsEnabled && requestedStartup != originalStartup)
                    {
                        startup.SetEnabled(requestedStartup); originalStartup = requestedStartup;
                    }
                }
                catch (Exception ex) { ShowNotice(dialog, "其他设置已保存，但开机自启未更新：" + ex.Message, "无法保存开机自启"); return; }
                dialog.Close(); Toast("设置已保存");
            };
            recordingSettings = dialog;
            GetSettingsButton(dialog, "SettingsRecordButton").Click += delegate { TogglePause(); };
            RefreshRecordingSettings(entries.Sum(entry => entry.Bytes));
            try { dialog.ShowDialog(); } finally { recordingSettings = null; }
        }
        private static Button GetSettingsButton(Window dialog, string name) { return (Button)dialog.FindName(name); }
    }
}
