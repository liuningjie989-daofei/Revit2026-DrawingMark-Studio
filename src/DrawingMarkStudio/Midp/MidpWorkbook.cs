using System.IO;
using System.IO.Compression;
using System.Xml;
using System.Xml.Linq;

namespace DrawingMarkStudio.Midp;

public sealed record SheetPart(string Name, string Path);
public sealed record DataRow(int Number, Dictionary<int, string> Cells)
{
    public string Get(int column) => Cells.GetValueOrDefault(column, "");
}

// Read only cell data. Never evaluate formulas or follow external links.
public static class MidpWorkbook
{
    private static XmlReader Reader(ZipArchive zip, string path)
    {
        var entry = zip.GetEntry(path) ?? throw new InvalidDataException($"工作簿缺少 {path}。");
        if (entry.Length > 128L * 1024 * 1024)
            throw new InvalidDataException("工作表过大，请另存所需专业的图纸清单。");
        return XmlReader.Create(entry.Open(), new XmlReaderSettings
        {
            DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null, CloseInput = true,
            MaxCharactersInDocument = 128L * 1024 * 1024
        });
    }

    private static ZipArchive Open(string path) =>
        new(new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite), ZipArchiveMode.Read);

    private static IEnumerable<XElement> Elements(ZipArchive zip, string path, string tag)
    {
        using var reader = Reader(zip, path);
        while (reader.Read())
        {
            if (reader.NodeType != XmlNodeType.Element || reader.LocalName != tag) continue;
            using var subtree = reader.ReadSubtree();
            yield return XElement.Load(subtree);
        }
    }

    public static List<SheetPart> Sheets(string path)
    {
        using var zip = Open(path);
        var targets = Elements(zip, "xl/_rels/workbook.xml.rels", "Relationship")
            .Where(r => ((string?)r.Attribute("Type"))?.EndsWith("/worksheet", StringComparison.Ordinal) == true
                && (string?)r.Attribute("TargetMode") != "External")
            .ToDictionary(r => (string)r.Attribute("Id")!, r => (string)r.Attribute("Target")!);
        var result = new List<SheetPart>();
        foreach (var sheet in Elements(zip, "xl/workbook.xml", "sheet"))
        {
            var id = sheet.Attributes().FirstOrDefault(a => a.Name.LocalName == "id")?.Value;
            if (id == null || !targets.TryGetValue(id, out var target)) continue;
            var part = new Uri(new Uri("https://workbook.invalid/xl/workbook.xml"), target);
            result.Add(new SheetPart((string)sheet.Attribute("name")!, Uri.UnescapeDataString(part.AbsolutePath.TrimStart('/'))));
        }
        if (result.Count == 0) throw new InvalidDataException("未找到可读取的工作表。");
        return result;
    }

    private static string RichText(XElement cell) => string.Concat(cell.Descendants()
        .Where(x => x.Name.LocalName == "t" && x.Parent?.Name.LocalName != "rPh").Select(x => x.Value));

    public static string ColumnName(int col)
    {
        string name = "";
        for (; col > 0; col = (col - 1) / 26)
            name = (char)('A' + (col - 1) % 26) + name;
        return name;
    }

    public static List<DataRow> Rows(string path, SheetPart sheet)
    {
        using var zip = Open(path);
        var strings = zip.GetEntry("xl/sharedStrings.xml") == null ? Array.Empty<string>() :
            Elements(zip, "xl/sharedStrings.xml", "si").Select(RichText).ToArray();
        var result = new List<DataRow>();
        int rowNumber = 0;
        foreach (var row in Elements(zip, sheet.Path, "row"))
        {
            rowNumber = (int?)row.Attribute("r") ?? rowNumber + 1;
            int col = 0;
            var cells = new Dictionary<int, string>();
            var ns = row.Name.Namespace;
            foreach (var c in row.Elements(ns + "c"))
            {
                string? address = (string?)c.Attribute("r");
                if (address == null) col++;
                else
                {
                    col = 0;
                    foreach (char ch in address.TakeWhile(char.IsAsciiLetter))
                        col = checked(col * 26 + char.ToUpperInvariant(ch) - 'A' + 1);
                }
                if (col is < 1 or > 16384) throw new InvalidDataException($"列地址 {address} 无效。");

                var v = c.Element(ns + "v")?.Value ?? "";
                var text = (string?)c.Attribute("t") switch
                {
                    "inlineStr" => RichText(c),
                    "s" => int.TryParse(v, out var i) && i >= 0 && i < strings.Length
                        ? strings[i] : throw new InvalidDataException($"单元格 {address} 的文本索引无效。"),
                    "e" => Error,
                    _ when v.Length == 0 && c.Element(ns + "f") != null => Uncached,
                    _ => v
                };
                if (!string.IsNullOrWhiteSpace(text)) cells[col] = text.Trim();
            }
            if (cells.Count > 0) result.Add(new DataRow(rowNumber, cells));
        }
        return result;
    }

    public const string Error = "〈Excel 错误〉";
    public const string Uncached = "〈公式无缓存〉";
}
