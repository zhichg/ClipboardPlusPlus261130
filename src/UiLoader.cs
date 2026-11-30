using System;
using System.Reflection;
using System.Windows;
using System.Windows.Markup;

namespace ClipboardPlusPlus
{
    internal static class UiLoader
    {
        internal static Window Load(string name)
        {
            using (var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream(name))
            {
                if (stream != null)
                {
                    var mapper = new XamlTypeMapper(new string[0]);
                    mapper.AddMappingProcessingInstruction("clr-namespace:ClipboardPlusPlus", "ClipboardPlusPlus", typeof(ImageGalleryPanel).Assembly.FullName);
                    return (Window)XamlReader.Load(stream, new ParserContext { XamlTypeMapper = mapper });
                }
            }
            return (Window)Application.LoadComponent(new Uri("src/" + name, UriKind.Relative));
        }
    }
}
