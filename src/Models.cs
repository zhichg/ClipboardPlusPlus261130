using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.IO;
using System.Linq;
using System.Runtime.Serialization;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows;

namespace ClipboardPlusPlus
{
    [DataContract]
    public sealed class ClipEntry : INotifyPropertyChanged
    {
        private static readonly HashSet<string> ImageExtensions = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            ".png", ".jpg", ".jpeg", ".jfif", ".gif", ".bmp", ".tif", ".tiff", ".webp",
            ".svg", ".ico", ".heic", ".heif", ".avif"
        };
        private bool imageFiles;
        [DataMember] public string Id { get; set; }
        [DataMember] public string Kind { get; set; }
        [DataMember] public string Text { get; set; }
        [DataMember] public string[] Paths { get; set; }
        [DataMember] public string ImageFile { get; set; }
        [DataMember] public string ThumbnailFile { get; set; }
        [DataMember] public string Fingerprint { get; set; }
        [DataMember] public DateTime CopiedAt { get; set; }
        [DataMember] public bool Favorite { get; set; }
        [DataMember] public string Note { get; set; }
        [DataMember] public bool Pinned { get; set; }
        [DataMember(EmitDefaultValue = false)] public string GroupId { get; set; }
        [DataMember] public int Width { get; set; }
        [DataMember] public int Height { get; set; }
        [DataMember] public long Bytes { get; set; }
        public bool IsPathText { get { return Kind == "File" && Text != null; } }
        public string Category { get { return imageFiles ? "Image" : Kind; } }
        internal bool IsImageFile { get { return Kind == "File" && imageFiles; } }
        internal string ImagePath { get { return Kind == "Image" ? Store.Resolve(ImageFile) : IsImageFile ? Paths[0] : null; } }
        public string KindLabel { get { return Kind == "Text" ? "文本" : Kind == "Link" ? "链接" : Category == "Image" ? "图片" : "文件"; } }
        public string Glyph { get { return Kind == "Text" ? "\uE8E4" : Kind == "Link" ? "\uE71B" : Category == "Image" ? "\uEB9F" : "\uE8B7"; } }
        internal void ClassifyFileDrop()
        {
            // Keep the file payload for pasting into Explorer. A mixed drop is one file record.
            imageFiles = Kind == "File" && !IsPathText && Paths != null && Paths.Length > 0
                && Paths.All(HasImageExtension) && !Paths.Any(Directory.Exists);
        }
        private static bool HasImageExtension(string path)
        {
            if (string.IsNullOrEmpty(path)) return false;
            int dot = path.LastIndexOf('.');
            return dot >= 0 && ImageExtensions.Contains(path.Substring(dot));
        }
        public string Title
        {
            get
            {
                if (Kind == "Image") return "图片 · " + Width + " × " + Height;
                if (Kind == "File") return Paths == null || Paths.Length == 0 ? "文件" : FilePathText.Name(Paths[0]) + (Paths.Length > 1 ? " 等 " + Paths.Length + " 个项目" : "");
                return FirstLine(Text ?? "", 140);
            }
        }
        public string Summary
        {
            get
            {
                if (Kind == "Image") return FormatBytes(Bytes) + " · 点击查看原图";
                if (Kind == "File") return Paths == null ? "" : string.Join("\n", Paths);
                return Flatten(Text ?? "", 260);
            }
        }
        // Titles and summaries are re-read whenever a list container is reused and for every entry during search;
        // they only look at the leading text instead of copying and splitting texts of up to 1,000,000 characters.
        internal static string FirstLine(string text, int limit)
        {
            for (int start = 0; start <= text.Length; )
            {
                int end = text.IndexOf('\n', start); if (end < 0) end = text.Length;
                int first = start; while (first < end && char.IsWhiteSpace(text[first])) first++;
                if (first < end)
                {
                    var line = new System.Text.StringBuilder();
                    for (int i = start; i < end && line.Length <= limit; i++) if (text[i] != '\r') line.Append(text[i]);
                    return line.Length > limit ? line.ToString(0, limit) + "…" : line.ToString();
                }
                start = end + 1;
            }
            return "空白文本";
        }
        internal static string Flatten(string text, int limit)
        {
            var value = new System.Text.StringBuilder(Math.Min(text.Length, limit) + 2);
            foreach (char c in text)
            {
                if (c == '\r') continue;
                if (c == '\n') value.Append("  "); else value.Append(c);
                if (value.Length > limit) break;
            }
            return value.Length > limit ? value.ToString(0, limit) + "…" : value.ToString();
        }
        public string TimeLabel { get { return CopiedAt.ToString("yyyy-MM-dd HH:mm:ss"); } }
        public string FullTime { get { return CopiedAt.ToString("yyyy年M月d日 dddd HH:mm:ss", ChineseCulture); } }
        // Where the history list places this record: its copy time, except that a record copied again from the list
        // keeps its place until the list is rebuilt, so a different record never slides under the pointer. Not saved.
        private DateTime? heldListTime;
        public DateTime ListedAt { get { return heldListTime ?? CopiedAt; } }
        internal void HoldListPosition() { if (heldListTime == null) heldListTime = CopiedAt; }
        internal bool ReleaseListPosition() { bool held = heldListTime != null; heldListTime = null; return held; }
        private static readonly System.Globalization.CultureInfo ChineseCulture = new System.Globalization.CultureInfo("zh-CN");
        public string FavoriteGlyph { get { return Favorite ? "\uE735" : ""; } }
        public string PinGlyph { get { return Favorite && Pinned ? "\uE718" : ""; } }
        public bool HasNote { get { return !string.IsNullOrWhiteSpace(Note); } }
        public bool IsProtected { get { return Favorite || HasNote; } }
        public string NotePreview { get { return HasNote ? "备注 · " + Note.Replace("\r", "").Replace("\n", "  ") : ""; } }
        public string DetailMeta { get { return Kind == "Image" ? Width + " × " + Height + " 像素 · " + FormatBytes(Bytes) : Kind == "File" ? (Paths == null ? 0 : Paths.Length) + (IsPathText ? " 个路径 · 路径文本" : " 个路径 · 原文件引用") : (Text ?? "").Length.ToString("N0") + " 个字符"; } }
        public string ImageMeta
        {
            get
            {
                if (!IsImageFile) return Width + " × " + Height;
                var preview = ImageCache.Thumbnail(this, ThumbnailChanged);
                return preview == null ? "" : preview.Dimensions;
            }
        }
        public string ImageSize
        {
            get
            {
                if (!IsImageFile) return FormatBytes(Bytes);
                var preview = ImageCache.Thumbnail(this, ThumbnailChanged);
                return preview == null ? "" : FormatBytes(preview.Bytes);
            }
        }
        public string ImageCardTitle { get { return IsImageFile ? Title : null; } }
        // List and gallery times follow the list position, so they agree with the order and the day headings.
        public string ShortTime { get { return ListedAt.ToString("MM-dd HH:mm:ss"); } }
        // The list groups rows by day, so a row only needs the time of day.
        public string RowTime { get { return ListedAt.ToString("HH:mm"); } }
        // The row's second line: what follows the title line for text, the site for a link, the paths for files.
        public string RowSummary
        {
            get
            {
                if (Kind == "File") return Paths == null ? "" : string.Join("   ", Paths.Take(3));
                if (Kind == "Link") { var links = LinkText.Extract(Text, 1); Uri uri; return links.Length > 0 && Uri.TryCreate(links[0], UriKind.Absolute, out uri) && uri.Host.Length > 0 ? "链接 · " + uri.Host : Summary; }
                if (Kind == "Text") { string rest = RestAfterFirstLine(Text ?? "", 260); return rest.Length > 0 ? rest : (Text ?? "").Length.ToString("N0") + " 个字符"; }
                return Summary;
            }
        }
        // Skips the first non-blank line (the row title) and flattens a bounded slice of what follows.
        internal static string RestAfterFirstLine(string text, int limit)
        {
            int start = 0;
            while (start < text.Length)
            {
                int end = text.IndexOf('\n', start, Math.Min(4096, text.Length - start));
                if (end < 0) return "";
                bool blank = true; for (int i = start; i < end && blank; i++) blank = char.IsWhiteSpace(text[i]);
                start = end + 1;
                if (!blank) break;
            }
            var value = new System.Text.StringBuilder(Math.Min(text.Length - Math.Min(start, text.Length), limit) + 2);
            for (int i = start; i < text.Length && value.Length <= limit; i++)
            {
                char c = text[i];
                if (c == '\r') continue;
                if (c == '\n') { if (value.Length > 0) value.Append("  "); } else value.Append(c);
            }
            string result = value.ToString().Trim();
            return result.Length > limit ? result.Substring(0, limit) + "…" : result;
        }
        // Set by the controller from the group order; not saved.
        public Brush GroupBrush { get; set; }
        public ImageSource Thumbnail
        {
            get
            {
                if (Category != "Image") return null;
                var preview = ImageCache.Thumbnail(this, ThumbnailChanged);
                return preview == null ? null : preview.Bitmap;
            }
        }
        private void ThumbnailChanged()
        {
            var app = Application.Current;
            if (app == null || app.Dispatcher.HasShutdownStarted) return;
            app.Dispatcher.BeginInvoke(new Action(delegate
            {
                var changed = PropertyChanged;
                if (changed == null) return;
                changed(this, new PropertyChangedEventArgs("Thumbnail"));
                if (!IsImageFile) return;
                changed(this, new PropertyChangedEventArgs("ImageMeta"));
                changed(this, new PropertyChangedEventArgs("ImageSize"));
            }));
        }
        public void Refresh() { if (PropertyChanged != null) PropertyChanged(this, new PropertyChangedEventArgs(null)); }
        public event PropertyChangedEventHandler PropertyChanged;
        // A copy is a record of its own (or a snapshot for saving) and is placed by its own copy time.
        public ClipEntry Clone() { var copy = (ClipEntry)MemberwiseClone(); copy.heldListTime = null; return copy; }
        public static BitmapImage ReadBitmap(string path, int width) { return ReadBitmap(path, width, 0); }
        public static BitmapImage ReadBitmap(string path, int width, int height)
        {
            if (string.IsNullOrEmpty(path) || !File.Exists(path)) return null;
            try
            {
                using (var stream = File.OpenRead(path)) return ReadBitmap(stream, width, height);
            }
            catch { return null; }
        }
        internal static BitmapImage ReadBitmap(Stream stream, int width, int height)
        {
            var bitmap = new BitmapImage();
            bitmap.BeginInit(); bitmap.CacheOption = BitmapCacheOption.OnLoad;
            if (width > 0) bitmap.DecodePixelWidth = width;
            else if (height > 0) bitmap.DecodePixelHeight = height;
            bitmap.StreamSource = stream; bitmap.EndInit(); bitmap.Freeze();
            return bitmap;
        }
        public static string FormatBytes(long bytes) { return bytes < 1024 * 1024 ? (bytes / 1024.0).ToString("0.#") + " KB" : (bytes / 1048576.0).ToString("0.#") + " MB"; }
    }
    [DataContract]
    public sealed class ClipGroup
    {
        [DataMember] public string Id { get; set; }
        [DataMember] public string Name { get; set; }
        public ClipGroup Clone() { return (ClipGroup)MemberwiseClone(); }
    }
    [DataContract]
    public sealed class NotebookFolder
    {
        [DataMember] public string Id { get; set; }
        [DataMember] public string Name { get; set; }
        public NotebookFolder Clone() { return (NotebookFolder)MemberwiseClone(); }
    }
    [DataContract]
    public sealed class NotebookEntry : INotifyPropertyChanged
    {
        [DataMember] public string Id { get; set; }
        [DataMember(EmitDefaultValue = false)] public string Name { get; set; }
        [DataMember(EmitDefaultValue = false)] public int? Order { get; set; }
        [DataMember] public string Text { get; set; }
        [DataMember] public DateTime CreatedAt { get; set; }
        [DataMember] public DateTime UpdatedAt { get; set; }
        [DataMember(EmitDefaultValue = false)] public string RichFile { get; set; }
        [DataMember(EmitDefaultValue = false)] public bool PreviewMode { get; set; }
        [DataMember(EmitDefaultValue = false)] public bool Pinned { get; set; }
        [DataMember(EmitDefaultValue = false)] public bool Archived { get; set; }
        [DataMember(EmitDefaultValue = false)] public string FolderId { get; set; }
        [DataMember(EmitDefaultValue = false)] public string Tags { get; set; }
        [DataMember(EmitDefaultValue = false)] public DateTime? DeletedAt { get; set; }
        [DataMember(EmitDefaultValue = false)] public List<NotebookVersion> Versions { get; set; }
        public string TabGlyph { get { return Pinned ? "\uE718" : "\uE70B"; } }
        private string summarySource, title, preview;
        public string Title { get { if (!string.IsNullOrWhiteSpace(Name)) return Name; UpdateSummary(); return title; } }
        public string Preview { get { UpdateSummary(); return preview; } }
        private void UpdateSummary()
        {
            if (object.ReferenceEquals(summarySource, Text) && title != null) return;
            var lines = new List<string>();
            using (var reader = new StringReader(Text ?? ""))
            {
                string line;
                while (lines.Count < 2 && (line = reader.ReadLine()) != null)
                {
                    if (string.IsNullOrWhiteSpace(line)) continue;
                    line = line.Trim(); lines.Add(line.Length > 80 ? line.Substring(0, 80) + "…" : line);
                }
            }
            title = lines.FirstOrDefault() ?? "新建记事本"; preview = lines.Skip(1).FirstOrDefault() ?? "暂无正文"; summarySource = Text;
        }
        public string TimeLabel { get { return UpdatedAt.ToString("MM-dd HH:mm"); } }
        public void Refresh() { if (PropertyChanged != null) PropertyChanged(this, new PropertyChangedEventArgs(null)); }
        public event PropertyChangedEventHandler PropertyChanged;
        public NotebookEntry Clone() { var copy = (NotebookEntry)MemberwiseClone(); copy.Versions = (Versions ?? new List<NotebookVersion>()).Select(v => v.Clone()).ToList(); return copy; }
    }
    [DataContract]
    public sealed class NotebookVersion
    {
        [DataMember] public DateTime SavedAt;
        [DataMember] public string Text;
        [DataMember] public string RichFile;
        public string Label { get { return SavedAt.ToString("yyyy-MM-dd HH:mm:ss") + " · " + (Text ?? "").Length.ToString("N0") + " 字"; } }
        public NotebookVersion Clone() { return (NotebookVersion)MemberwiseClone(); }
    }
    [DataContract]
    public sealed class AppState
    {
        [DataMember] public List<ClipEntry> Entries = new List<ClipEntry>();
        [DataMember] public List<ClipGroup> Groups = new List<ClipGroup>();
        [DataMember(EmitDefaultValue = false)] public string NotebookText = "";
        [DataMember] public List<NotebookEntry> Notebooks = new List<NotebookEntry>();
        [DataMember(EmitDefaultValue = false)] public List<NotebookFolder> NotebookFolders = new List<NotebookFolder>();
        [DataMember(EmitDefaultValue = false)] public string NotebookScope;
        [DataMember(EmitDefaultValue = false)] public List<NotebookEntry> DeletedNotebooks = new List<NotebookEntry>();
        [DataMember(EmitDefaultValue = false)] public string ActiveNotebookId;
        [DataMember] public int MaxItems = 500;
        [DataMember] public int MaxMegabytes = 100;
        [DataMember] public bool Paused;
        [DataMember(EmitDefaultValue = false)] public string LastView;
        [DataMember(EmitDefaultValue = false)] public string LastHistoryType;
        [DataMember(EmitDefaultValue = false)] public bool RegexSearch;
    }
}
