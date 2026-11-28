using System.IO;
using System.Xml;
using AvaloniaEdit.Highlighting;
using AvaloniaEdit.Highlighting.Xshd;

namespace PakForge.Services;

public static class JsonHighlightingHelper
{
    private const string JsonDarkXshd = """
        <?xml version="1.0"?>
        <SyntaxDefinition name="JsonDark" xmlns="http://icsharpcode.net/sharpdevelop/syntaxdefinition/2008">
          <Color name="Key" foreground="#7DD3FC" />
          <Color name="String" foreground="#A7F3D0" />
          <Color name="Number" foreground="#FDBA74" />
          <Color name="Bool" foreground="#C4B5FD" fontWeight="bold" />
          <Color name="Null" foreground="#F87171" fontWeight="bold" />
          <Color name="Punctuation" foreground="#64748B" />
          <Color name="Comment" foreground="#64748B" fontStyle="italic" />

          <RuleSet>
            <Span color="Comment" begin="//" />
            <Rule color="Key">
              "([^"\\]|\\.)*"(?=\s*:)
            </Rule>
            <Span color="String">
              <Begin>"</Begin>
              <End>"</End>
              <RuleSet>
                <Span begin="\\" end="." />
              </RuleSet>
            </Span>
            <Keywords color="Bool">
              <Word>true</Word>
              <Word>false</Word>
            </Keywords>
            <Keywords color="Null">
              <Word>null</Word>
            </Keywords>
            <Rule color="Number">
              -?\b\d+(\.\d+)?([eE][+-]?\d+)?\b
            </Rule>
            <Rule color="Punctuation">
              [\{\}\[\],:]
            </Rule>
          </RuleSet>
        </SyntaxDefinition>
        """;

    private static IHighlightingDefinition? _cached;

    public static IHighlightingDefinition GetJsonDarkHighlighting()
    {
        if (_cached != null) return _cached;
        using var sr = new StringReader(JsonDarkXshd);
        using var xr = XmlReader.Create(sr);
        _cached = HighlightingLoader.Load(xr, HighlightingManager.Instance);
        return _cached;
    }
}
