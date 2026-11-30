using System;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace ClipboardPlusPlus
{
    // Notebook cut and copy through the selection toolbar, the context menu and the keyboard (all one command path).
    public sealed partial class MainController
    {
        [DllImport("user32.dll")] private static extern IntPtr GetProcessWindowStation();
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern bool GetUserObjectInformation(IntPtr handle, int index, StringBuilder info, int length, out int needed);

        // True on a non-interactive window station: its clipboard belongs to the test, not to the user.
        private static string privateClipboardSkipReason;
        private static bool PrivateClipboard()
        {
            var name = new StringBuilder(256); int needed;
            bool isolated = GetUserObjectInformation(GetProcessWindowStation(), 2, name, name.Capacity * 2, out needed) // UOI_NAME
                && !string.Equals(name.ToString(), "WinSta0", StringComparison.OrdinalIgnoreCase);
            if (!isolated) return false;
            if (NativeFileClipboard.OpenClipboard(IntPtr.Zero)) { NativeFileClipboard.CloseClipboard(); return true; }
            privateClipboardSkipReason = "隔离窗口站无法访问剪贴板（错误 " + Marshal.GetLastWin32Error() + "），跳过真实剪切复制粘贴检查";
            return false;
        }

        // Expects the editor to start with "选中文字" selected. Leaves the text as it found it.
        private async Task VerifyNotebookCut(NotebookEditor editor, Action<string, bool> assert)
        {
            Func<string> clipboardText = () => { try { return Clipboard.GetText(); } catch (Exception) { return null; } };
            Func<string, bool> clipboardHas = format => { try { return Clipboard.ContainsData(format); } catch (Exception) { return false; } };
            string before = editor.Text;
            notebookButtons["Copy"].RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); await Task.Delay(30);
            assert("浮条复制写入剪贴板并保留原文和选区", clipboardText() == "选中文字" && editor.Text == before && editor.SelectedText == "选中文字");
            assert("复制同时提供富文本格式且不带内部标记，照常进入剪贴板历史", clipboardHas(DataFormats.Rtf) && clipboardHas(DataFormats.XamlPackage) &&
                clipboardHas(DataFormats.Xaml) && clipboardText() != null && !clipboardHas(ClipboardWriter.InternalFormat));
            notebookButtons["Cut"].RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); await Task.Delay(30);
            bool toolbarCut = editor.Text == before.Substring(4);
            assert("浮条剪切写入剪贴板并删除所选文字", clipboardText() == "选中文字" && toolbarCut && editor.SelectionLength == 0);
            if (toolbarCut) ApplicationCommands.Undo.Execute(null, editor);
            assert("剪切可以一步撤销", toolbarCut && editor.Text == before);
            editor.Select(0, 2); ApplicationCommands.Cut.Execute(null, editor); await Task.Delay(30);
            bool commandCut = editor.Text == before.Substring(2);
            assert("快捷键与右键菜单的剪切同样生效", clipboardText() == "选中" && commandCut);
            var target = new RichTextBox(); target.Document.Blocks.Clear(); ApplicationCommands.Paste.Execute(null, target);
            assert("剪切内容可粘贴回富文本", new TextRange(target.Document.ContentStart, target.Document.ContentEnd).Text.Contains("选中"));
            if (commandCut) ApplicationCommands.Undo.Execute(null, editor);
            assert("只读时不剪切", ReadOnlyCutKeepsText(editor));
        }

        private static bool ReadOnlyCutKeepsText(NotebookEditor editor)
        {
            string text = editor.Text; bool wasReadOnly = editor.IsReadOnly;
            editor.Select(0, 2); editor.IsReadOnly = true;
            try { ApplicationCommands.Cut.Execute(null, editor); return editor.Text == text && !editor.CopySelection(true); }
            finally { editor.IsReadOnly = wasReadOnly; }
        }

        private async Task VerifyNotebookImageCut(Action<string, bool> assert)
        {
            var target = new NotebookEditor();
            var host = new Window { Owner = window, Width = 600, Height = 400, ShowInTaskbar = false, Content = new AdornerDecorator { Child = target } };
            var pixels = new byte[32 * 24 * 4];
            for (int i = 0; i < pixels.Length; i += 4)
            { pixels[i] = 31; pixels[i + 1] = (byte)(i % 240); pixels[i + 2] = 201; pixels[i + 3] = i < pixels.Length / 2 ? (byte)255 : (byte)128; }
            var original = BitmapSource.Create(32, 24, 96, 96, PixelFormats.Bgra32, null, pixels, 32 * 4); original.Freeze();
            host.Show();
            try
            {
                foreach (string mode in new[] { "单张图片", "图片所在段落", "文字与图片" })
                {
                    target.Text = "保留前文\r\n"; target.CaretPosition = target.Document.ContentEnd; target.InsertImage(original);
                    // Start with a loaded image, as in a real notebook, and let each command finish its input turn.
                    string fixture = Store.SaveNotebookPackage(target.Package());
                    target.LoadNote(new NotebookEntry { Text = target.Text, RichFile = fixture });
                    var inline = (InlineUIContainer)FindNotebookImages(target.Document).Single().Parent;
                    if (mode == "单张图片") target.Selection.Select(inline.ElementStart, inline.ElementEnd);
                    else if (mode == "图片所在段落") target.Selection.Select(inline.ElementStart.Paragraph.ElementStart, inline.ElementStart.Paragraph.ElementEnd);
                    else target.SelectAll();
                    target.Focus(); ApplicationCommands.Cut.Execute(null, target);
                    await Task.Delay(30);
                    assert(mode + "剪切后删除原图", !FindNotebookImages(target.Document).Any());
                    ApplicationCommands.Paste.Execute(null, target); await Task.Delay(30);
                    assert(mode + "粘贴保持原始像素与半透明区域，不再变为空白", NotebookImagePixelsMatch(target, pixels));
                    if (mode == "文字与图片") assert("图文混合剪切粘贴保留文字", target.Text.Contains("保留前文"));
                    if (mode == "单张图片")
                    {
                        ApplicationCommands.Undo.Execute(null, target);
                        await Task.Delay(30);
                        assert("图片粘贴可以一步撤销", !FindNotebookImages(target.Document).Any());
                        ApplicationCommands.Undo.Execute(null, target);
                        await Task.Delay(30);
                        assert("图片剪切可以一步撤销并恢复原始像素", NotebookImagePixelsMatch(target, pixels));
                        ApplicationCommands.Redo.Execute(null, target); await Task.Delay(30);
                        ApplicationCommands.Redo.Execute(null, target); await Task.Delay(30);
                        assert("重做图片剪切与粘贴后仍保持原始像素", NotebookImagePixelsMatch(target, pixels));
                    }
                    string package = Store.SaveNotebookPackage(target.Package());
                    target.LoadNote(new NotebookEntry { Text = target.Text, RichFile = package });
                    assert(mode + "保存重载后仍保留像素与透明度", NotebookImagePixelsMatch(target, pixels));
                }
                foreach (bool invalidPng in new[] { false, true })
                {
                    target.Text = "";
                    var data = new DataObject(); data.SetData(DataFormats.Bitmap, original);
                    using (var stream = new MemoryStream(new byte[] { 1, 2, 3 }))
                    {
                        if (invalidPng) data.SetData("PNG", stream, false);
                        target.RaiseEvent(new DataObjectPastingEventArgs(data, false, DataFormats.Bitmap) { RoutedEvent = DataObject.PastingEvent });
                    }
                    assert(invalidPng ? "无效PNG仍可回退到有效位图粘贴" : "仅有位图格式时仍正常粘贴", NotebookImagePixelsMatch(target, pixels));
                }
            }
            finally { host.Close(); window.Activate(); }
        }

        private static bool NotebookImagePixelsMatch(NotebookEditor editor, byte[] expected)
        {
            var image = FindNotebookImages(editor.Document).SingleOrDefault();
            var source = image == null ? null : image.Source as BitmapSource;
            if (source == null || source.PixelWidth != 32 || source.PixelHeight != 24) return false;
            var bitmap = new FormatConvertedBitmap(source, PixelFormats.Bgra32, null, 0);
            var actual = new byte[32 * 24 * 4]; bitmap.CopyPixels(actual, 32 * 4, 0);
            return actual.SequenceEqual(expected);
        }
    }
}
