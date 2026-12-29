using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using DrawingMarkStudio.Midp;

namespace DrawingMarkStudio.Exporting;

public enum SheetNaming { NumberRevision, Number, NumberTitle }
public enum OutputFormat { PDF, DWG }
public sealed record ExportJob(ProjectSheet Sheet, OutputFormat Format, string Folder, string Stem, string? Setup)
{
    public string PathName => Path.Combine(Folder, Stem + "." + Format.ToString().ToLowerInvariant());
}

public sealed record BatchResult(string Directory, int Total, int Success, int Failed, bool Stopped);

public static class BatchFiles
{
    public static IReadOnlyList<ProjectSheet> PassedSheets(IEnumerable<Finding> findings) =>
        findings.Where(f => f.Passed && f.Actual != null).Select(f => f.Actual!).ToList();

    public static string FileStem(ProjectSheet sheet, SheetNaming naming)
    {
        var raw = sheet.Number + (naming switch
        {
            SheetNaming.NumberRevision when sheet.Revision.Length > 0 => $"[{sheet.Revision}]",
            SheetNaming.NumberTitle => " - " + sheet.Title,
            _ => ""
        });
        string name = Regex.Replace(raw, @"[<>:""/\\|?*\x00-\x1F]", "_").Trim().TrimEnd('.', ' ');
        if (name.Length == 0) return "_";
        return Regex.IsMatch(name, @"^(CON|PRN|AUX|NUL|COM[1-9]|LPT[1-9])(\.|$)", RegexOptions.IgnoreCase)
            ? "_" + name : name;
    }

    private static string CsvCell(string value)
    {
        if (Regex.IsMatch(value, @"^\s*[=+@-]")) value = "'" + value;
        return "\"" + value.Replace("\"", "\"\"") + "\"";
    }

    public static BatchResult Write(string parent, IReadOnlyList<ProjectSheet> sheets, SheetNaming naming,
        IReadOnlyDictionary<OutputFormat, string?> formats, Func<ExportJob, bool> export,
        Func<ExportJob, int, int, bool> before, bool checkedOnly = false, IReadOnlyList<string>? exceptions = null)
    {
        if (!Directory.Exists(parent)) throw new DirectoryNotFoundException("请选择已有的输出文件夹。");
        if (sheets.Count == 0 || formats.Count == 0) throw new ArgumentException("请选择图纸及导出格式。");
        var root = Path.Combine(parent, $"出图_{DateTime.Now:yyyyMMdd_HHmmss}_{Guid.NewGuid().ToString("N")[..6]}");
        if (Directory.Exists(root)) throw new IOException("批次目录已存在，请重试。");
        var jobs = new List<ExportJob>();
        var used = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var sheet in sheets)
        {
            string stem = FileStem(sheet, naming);
            if (!used.Add(stem)) throw new IOException($"导出名称重复：{stem}。请更换命名方式或调整选图。");
            foreach (var (format, setup) in formats)
            {
                var job = new ExportJob(sheet, format, Path.Combine(root, format.ToString()), stem, setup);
                if (job.PathName.Length >= 260 || stem.Length > 251)
                    throw new IOException($"文件路径过长：{sheet.Number}。请缩短输出路径或改用图号命名。");
                jobs.Add(job);
            }
        }
        foreach (var dir in jobs.Select(j => j.Folder).Distinct()) Directory.CreateDirectory(dir);
        var marker = Path.Combine(root, "INCOMPLETE.txt");
        File.WriteAllText(marker, "导出未全部完成，请先复核导出记录。");
        using var manifest = new StreamWriter(Path.Combine(root, "Transmittal.csv"), false, new UTF8Encoding(true)) { AutoFlush = true };
        manifest.WriteLine("Sheet Number,Sheet Name,Revision,Scale,Format,Relative File,Setup,Review");
        var review = checkedOnly ? (exceptions?.Count > 0 ? "MIDP matched - QA exceptions" : "MIDP matched - sheet QA passed") : "Manual - unchecked";
        using var log = new StreamWriter(Path.Combine(root, "导出记录.txt"), false, new UTF8Encoding(true)) { AutoFlush = true };
        log.WriteLine(review);
        if (exceptions != null) foreach (var issue in exceptions) log.WriteLine(issue);
        int success = 0, failed = 0;
        bool stopped = false;
        foreach (var job in jobs)
        {
            if (!before(job, success + failed, jobs.Count)) { stopped = true; break; }
            string status;
            try
            {
                if (File.Exists(job.PathName)) throw new IOException("目标已存在，未覆盖");
                if (!export(job)) throw new IOException("Revit 返回导出失败");
                if (!File.Exists(job.PathName) || new FileInfo(job.PathName).Length == 0)
                    throw new IOException("未找到非空的预期文件，请检查输出目录");
                status = "成功";
                success++;
            }
            catch (OperationCanceledException) { status = "取消"; stopped = true; }
            catch (Exception ex) { failed++; status = "失败 · " + ex.Message; }
            if (status == "成功")
            {
                var row = new[] { job.Sheet.Number, job.Sheet.Title, job.Sheet.Revision, job.Sheet.Scale,
                    job.Format.ToString(), Path.GetRelativePath(root, job.PathName), job.Setup ?? "Default", review };
                manifest.WriteLine(string.Join(",", row.Select(CsvCell)));
            }
            log.WriteLine($"{job.Format}\t{job.Sheet.Number}\t{Path.GetFileName(job.PathName)}\t{job.Setup ?? "默认设置"}\t{status}");
            if (stopped) break;
        }
        log.WriteLine($"计划 {jobs.Count}，成功 {success}，失败 {failed}，取消或未执行 {jobs.Count - success - failed}");
        if (success == jobs.Count) File.Delete(marker);
        return new BatchResult(root, jobs.Count, success, failed, stopped);
    }
}
