using System.Diagnostics;
using System.IO;
using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using DrawingMarkStudio.Models;

namespace DrawingMarkStudio.Services;

public sealed class CloudFamilyService
{
    public static List<CloudSiteItem> GetBuiltInSites() => new()
    {
        new() { Name = "BIMobject", Url = "https://www.bimobject.com/", Tag = "全球最大免费品牌族库" },
        new() { Name = "BIMsmith Market", Url = "https://market.bimsmith.com/", Tag = "免费建筑/机电族" },
        new() { Name = "RevitCity", Url = "https://www.revitcity.com/downloads.php", Tag = "老牌免费社区族库" },
        new() { Name = "Modlar", Url = "https://www.modlar.com/bim/", Tag = "免费建筑产品 BIM" },
        new() { Name = "NBS National BIM Library", Url = "https://source.thenbs.com/", Tag = "英标/国际免费族" },
        new() { Name = "ARCAT BIM", Url = "https://www.arcat.com/bim/bim_objects.shtml", Tag = "免注册直接下载 .rfa" }
    };

    public static void OpenUrl(string url)
    {
        if (string.IsNullOrWhiteSpace(url)) return;
        var target = url.Trim();
        if (!target.StartsWith("http://", StringComparison.OrdinalIgnoreCase) &&
            !target.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
            target = "https://" + target;

        Process.Start(new ProcessStartInfo(target) { UseShellExecute = true });
    }

    public static List<FileInfo> GetRecentDownloadedRfas(int maxCount = 8)
    {
        var downloads = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads");
        if (!Directory.Exists(downloads)) return new List<FileInfo>();

        return new DirectoryInfo(downloads)
            .GetFiles("*.rfa", SearchOption.TopDirectoryOnly)
            .OrderByDescending(f => f.LastWriteTime)
            .Take(maxCount)
            .ToList();
    }

    public ExecutionResult LoadRfaIntoProject(UIDocument uiDoc, string rfaPath)
    {
        if (string.IsNullOrWhiteSpace(rfaPath) || !File.Exists(rfaPath))
            return new ExecutionResult { Success = false, Summary = "未找到指定的 .rfa 族文件。", Logs = new() { $"路径无效：{rfaPath}" } };

        var doc = uiDoc.Document;
        using var tx = new Transaction(doc, "DeliverBIM - 云族库一键载入族");
        tx.Start();
        var loaded = doc.LoadFamily(rfaPath, out var fam);
        tx.Commit();

        if (!loaded || fam == null)
            return new ExecutionResult { Success = false, Summary = $"载入失败或项目已存在同名族：{Path.GetFileName(rfaPath)}", Logs = new() { rfaPath } };

        return new ExecutionResult
        {
            Success = true,
            Summary = $"已成功载入族：{fam.Name}（可在项目浏览器中直接拖放）。",
            Logs = new() { $"文件：{rfaPath}", $"族名：{fam.Name}" }
        };
    }
}
