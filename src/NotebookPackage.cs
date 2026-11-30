using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.IO;
using System.IO.Packaging;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Xml;

namespace ClipboardPlusPlus
{
    // Opens saved notes. WPF's own loading runs the package through its general XAML loader and then pastes the result into
    // the document paragraph by paragraph, which for a long note takes several times as long as laying it out. Saved notes
    // only hold text, lists, tables, links and pictures, so those are built directly and give the same document. A package
    // with anything else, or that cannot be read this way, is left to WPF.
    internal static class NotebookPackage
    {
        // Packages opened directly and by WPF since the program started.
        internal static int Direct, Fallbacks;

        // Fills an empty document that no editor shows yet.
        internal static void Load(FlowDocument document, byte[] package)
        {
            try { if (new NotebookPackageReader(document).Read(package)) { Direct++; return; } }
            catch (Exception) { } // WPF's loader decides, and reports what is wrong with the file.
            Fallbacks++;
            document.Blocks.Clear();
            using (var stream = new MemoryStream(package)) new TextRange(document.ContentStart, document.ContentEnd).Load(stream, DataFormats.XamlPackage);
        }
    }

    internal sealed class NotebookPackageReader
    {
        private const string XamlNamespace = "http://schemas.microsoft.com/winfx/2006/xaml/presentation";
        private static readonly Dictionary<string, DependencyPropertyDescriptor> properties = new Dictionary<string, DependencyPropertyDescriptor>();
        private static int payloads;
        private readonly FlowDocument document;
        // Values written many times over (a size, a margin, a colour) are converted once and shared.
        private readonly Dictionary<string, object> values = new Dictionary<string, object>();
        // What the package's root sets and the document does not have: every top-level block takes it, as when WPF pastes.
        private readonly List<KeyValuePair<DependencyProperty, object>> context = new List<KeyValuePair<DependencyProperty, object>>();

        internal NotebookPackageReader(FlowDocument document) { this.document = document; }

        // False when the package holds something this reader does not know; the document may then be partly filled.
        internal bool Read(byte[] bytes)
        {
            using (var stream = new MemoryStream(bytes))
            using (var package = Package.Open(stream, FileMode.Open, FileAccess.Read))
            {
                var name = new Uri("/Xaml/Document.xaml", UriKind.Relative);
                if (!package.PartExists(name)) return false;
                var part = package.GetPart(name);
                // Pictures keep the kind of address WPF gives them, which undoing their removal reads them back from.
                Uri payload = PackUriHelper.Create(new Uri("payload://note" + payloads++), name), source = PackUriHelper.GetPackageUri(payload);
                PackageStore.AddPackage(source, package);
                try { using (var xml = XmlReader.Create(part.GetStream(FileMode.Open, FileAccess.Read))) return ReadSection(xml, payload); }
                finally { PackageStore.RemovePackage(source); }
            }
        }

        private bool ReadSection(XmlReader xml, Uri payload)
        {
            if (xml.MoveToContent() != XmlNodeType.Element || xml.LocalName != "Section" || xml.NamespaceURI != XamlNamespace || xml.IsEmptyElement || !ReadContext(xml)) return false;
            var open = new Stack<DependencyObject>(); open.Push(document);
            StringBuilder text = null;
            while (xml.Read())
            {
                if (xml.NodeType == XmlNodeType.Element)
                {
                    if (xml.NamespaceURI != XamlNamespace) return false;
                    string name = xml.LocalName; bool empty = xml.IsEmptyElement; var parent = open.Peek();
                    if (name == parent.GetType().Name + ".TextDecorations") { if (empty || text != null && text.Length > 0 || !ReadDecorations(xml, parent)) return false; continue; }
                    if (text != null) return false;
                    if (name == "Image.Source" && parent is Image || name == "Table.Columns" && parent is Table) { if (xml.HasAttributes) return false; continue; }
                    if (name == "BitmapImage")
                    {
                        if (!(parent is Image) || !empty || !ReadBitmap(xml, (Image)parent, payload)) return false;
                        continue;
                    }
                    var element = Create(name);
                    if (element == null || !ReadAttributes(xml, element) || !Attach(parent, element)) return false;
                    if (empty) continue;
                    open.Push(element);
                    if (element is Run) text = new StringBuilder();
                }
                else if (xml.NodeType == XmlNodeType.EndElement)
                {
                    if (xml.LocalName == "Image.Source" || xml.LocalName == "Table.Columns") continue;
                    if (open.Count == 1) return xml.LocalName == "Section";
                    var run = open.Pop() as Run;
                    if (run != null) { if (text.Length > 0) run.Text = text.ToString(); text = null; }
                }
                else if (xml.NodeType == XmlNodeType.Text || xml.NodeType == XmlNodeType.CDATA || xml.NodeType == XmlNodeType.Whitespace || xml.NodeType == XmlNodeType.SignificantWhitespace)
                {
                    if (text == null) return false;
                    text.Append(xml.Value);
                }
                else if (xml.NodeType != XmlNodeType.Comment) return false;
            }
            return false;
        }

        private static DependencyObject Create(string name)
        {
            switch (name)
            {
                case "Paragraph": return new Paragraph();
                case "Run": return new Run();
                case "Span": return new Span();
                case "Hyperlink": return new Hyperlink();
                case "LineBreak": return new LineBreak();
                case "List": return new List();
                case "ListItem": return new ListItem();
                case "Table": return new Table();
                case "TableColumn": return new TableColumn();
                case "TableRowGroup": return new TableRowGroup();
                case "TableRow": return new TableRow();
                case "TableCell": return new TableCell();
                case "InlineUIContainer": return new InlineUIContainer();
                case "Image": return new Image();
                default: return null;
            }
        }

        // Elements are attached before their content is read: each then joins the document once, not once per level.
        private bool Attach(DependencyObject parent, DependencyObject child)
        {
            var block = child as Block; var inline = child as Inline;
            var cell = parent as TableCell; var item = parent as ListItem; var paragraph = parent as Paragraph; var span = parent as Span; var table = parent as Table;
            if (block != null)
            {
                if (parent == document)
                {
                    foreach (var value in context) if (block.ReadLocalValue(value.Key) == DependencyProperty.UnsetValue) block.SetValue(value.Key, value.Value);
                    document.Blocks.Add(block);
                }
                else if (cell != null) cell.Blocks.Add(block);
                else if (item != null) item.Blocks.Add(block);
                else return false;
                return true;
            }
            if (inline != null)
            {
                if (paragraph != null) paragraph.Inlines.Add(inline);
                else if (span != null) span.Inlines.Add(inline);
                else return false;
                return true;
            }
            if (child is ListItem && parent is List) { ((List)parent).ListItems.Add((ListItem)child); return true; }
            if (child is TableColumn && table != null) { table.Columns.Add((TableColumn)child); return true; }
            if (child is TableRowGroup && table != null) { table.RowGroups.Add((TableRowGroup)child); return true; }
            if (child is TableRow && parent is TableRowGroup) { ((TableRowGroup)parent).Rows.Add((TableRow)child); return true; }
            if (child is TableCell && parent is TableRow) { ((TableRow)parent).Cells.Add((TableCell)child); return true; }
            if (child is Image && parent is InlineUIContainer && ((InlineUIContainer)parent).Child == null) { ((InlineUIContainer)parent).Child = (Image)child; return true; }
            return false;
        }

        // A line under and through the same text is written as elements; one of them alone is an attribute.
        private static bool ReadDecorations(XmlReader xml, DependencyObject owner)
        {
            var decorations = new TextDecorationCollection(); int depth = xml.Depth;
            while (xml.Read() && xml.Depth > depth)
            {
                if (xml.NodeType == XmlNodeType.EndElement) continue;
                if (xml.NodeType != XmlNodeType.Element) return false;
                if (xml.LocalName == "TextDecorationCollection" && !xml.IsEmptyElement) continue;
                string location = xml.GetAttribute("Location"); TextDecorationLocation value;
                if (xml.LocalName != "TextDecoration" || !xml.IsEmptyElement || xml.AttributeCount != 1 || !Enum.TryParse(location, out value)) return false;
                decorations.Add(new TextDecoration { Location = value });
            }
            decorations.Freeze(); owner.SetValue(Inline.TextDecorationsProperty, decorations);
            return true;
        }

        private static bool ReadBitmap(XmlReader xml, Image image, Uri payload)
        {
            if (image.Source != null || xml.AttributeCount != 2 || xml.GetAttribute("CacheOption") != "OnLoad") return false;
            string address = xml.GetAttribute("UriSource"); if (string.IsNullOrEmpty(address)) return false;
            var bitmap = new BitmapImage();
            bitmap.BeginInit();
            ((IUriContext)bitmap).BaseUri = payload;
            bitmap.UriSource = new Uri(address, UriKind.Relative); bitmap.CacheOption = BitmapCacheOption.OnLoad;
            bitmap.EndInit();
            if (bitmap.CanFreeze) bitmap.Freeze();
            image.Source = bitmap;
            return true;
        }

        private bool ReadAttributes(XmlReader xml, DependencyObject element)
        {
            if (!xml.MoveToFirstAttribute()) return true;
            do
            {
                if (xml.Prefix == "xmlns" || xml.Name == "xmlns" || xml.Name == "xml:space") continue;
                DependencyProperty property; object value;
                if (!Convert(element.GetType(), xml.Name, xml.Value, out property, out value)) return false;
                element.SetValue(property, value);
            } while (xml.MoveToNextAttribute());
            xml.MoveToElement(); return true;
        }

        private bool ReadContext(XmlReader xml)
        {
            if (!xml.MoveToFirstAttribute()) return true;
            do
            {
                if (xml.Prefix == "xmlns" || xml.Name == "xmlns" || xml.Name == "xml:space") continue;
                DependencyProperty property; object value;
                if (xml.Name == "HasTrailingParagraphBreakOnPaste" || !Convert(typeof(Section), xml.Name, xml.Value, out property, out value)) return false;
                // A document outside an editor is justified, although it does not say so before it has content: WPF finds a
                // note's alignment different from that and writes it on every block.
                bool same = property == Block.TextAlignmentProperty ? Equals(value, TextAlignment.Justify) : Same(document.GetValue(property), value);
                if (!same) context.Add(new KeyValuePair<DependencyProperty, object>(property, value));
            } while (xml.MoveToNextAttribute());
            xml.MoveToElement(); return true;
        }

        private static bool Same(object a, object b)
        {
            var brushA = a as SolidColorBrush; var brushB = b as SolidColorBrush;
            if (brushA != null && brushB != null) return brushA.Color == brushB.Color && brushA.Opacity == brushB.Opacity;
            return Equals(a, b);
        }

        // The property an attribute sets and its value. Markup extensions, events and unknown names are not read here.
        private bool Convert(Type owner, string name, string text, out DependencyProperty property, out object value)
        {
            property = null; value = null;
            if (name == "xml:lang") { property = FrameworkContentElement.LanguageProperty; value = XmlLanguage.GetLanguage(text); return true; }
            if (text.Length > 0 && text[0] == '{') return false;
            string key = owner.Name + " " + name; DependencyPropertyDescriptor descriptor;
            if (!properties.TryGetValue(key, out descriptor))
            {
                int dot = name.IndexOf('.');
                descriptor = dot < 0 ? DependencyPropertyDescriptor.FromName(name, owner, owner) : DependencyPropertyDescriptor.FromName(name.Substring(dot + 1), Holder(name.Substring(0, dot)), owner);
                properties[key] = descriptor;
            }
            if (descriptor == null || descriptor.IsReadOnly) return false;
            property = descriptor.DependencyProperty;
            if (property.PropertyType == typeof(object) || property.PropertyType == typeof(string)) { value = text; return true; }
            key += "=" + text;
            if (values.TryGetValue(key, out value)) return true;
            value = descriptor.Converter.ConvertFromInvariantString(text);
            var freezable = value as Freezable; if (freezable != null && freezable.CanFreeze) freezable.Freeze();
            values[key] = value;
            return true;
        }
        private static Type Holder(string name)
        {
            return name == "Typography" ? typeof(Typography) : name == "NumberSubstitution" ? typeof(NumberSubstitution) : typeof(DependencyObject);
        }
    }
}
