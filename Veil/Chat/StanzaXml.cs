using System.Linq;
using System.Security;
using System.Xml;
using System.Xml.Linq;

namespace Veil.Chat;

internal static class StanzaXml
{
    // Stanzas rely on prefixes declared on the stream header, so parse them inside a wrapper that declares them.
    private const string WrapperOpen = "<veil-wrap xmlns:stream='http://etherx.jabber.org/streams'>";
    private const string WrapperClose = "</veil-wrap>";

    public static XElement? TryParse(string stanza)
    {
        try
        {
            var root = XElement.Parse(WrapperOpen + stanza + WrapperClose, LoadOptions.PreserveWhitespace);
            var element = root.Elements().FirstOrDefault();
            element?.Remove();
            return element;
        }
        catch (XmlException)
        {
            return null;
        }
    }

    public static string Serialize(XElement element) => element.ToString(SaveOptions.DisableFormatting);

    public static string Escape(string text) => SecurityElement.Escape(text) ?? string.Empty;

    public static XElement? Child(XElement parent, string localName) =>
        parent.Elements().FirstOrDefault(e => e.Name.LocalName == localName);
}
