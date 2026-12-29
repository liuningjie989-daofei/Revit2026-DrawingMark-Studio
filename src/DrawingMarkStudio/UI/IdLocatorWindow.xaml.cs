using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using DrawingMarkStudio.Commands;
using DrawingMarkStudio.Services;
using Microsoft.Win32;

namespace DrawingMarkStudio.UI;

public partial class IdLocatorWindow : Window
{
    private const string Focus3DViewName = "DeliverBIM_3D_Focus";
    private const double SectionBoxPaddingFt = 1.5; // ~457 mm margin around target clash element

    private readonly StudioExternalEventHandler _handler;
    private readonly ExternalEvent _externalEvent;
    private readonly List<long> _ids = new();
    private readonly HashSet<long> _visited = new();
    private int _currentIndex = -1;
    private string _lastSelectedIdsText = string.Empty;
    private bool _suppressListSelect;

    public IdLocatorWindow(StudioExternalEventHandler handler, ExternalEvent externalEvent)
    {
        InitializeComponent();
        StudioUi.Attach(this);
        _handler = handler;
        _externalEvent = externalEvent;

        var cfg = UserSettingsService.Load();
        ChkZoomTo.IsChecked = cfg.IdLocatorZoom;
        Chk3DFocus.IsChecked = cfg.IdLocator3DFocus;
        Closed += (_, _) => SaveLocatorPrefs();
    }

    private void SaveLocatorPrefs()
    {
        var cfg = UserSettingsService.Load();
        cfg.IdLocatorZoom = ChkZoomTo.IsChecked == true;
        cfg.IdLocator3DFocus = Chk3DFocus.IsChecked == true;
        UserSettingsService.Save(cfg);
    }

    private void TitleBar_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (e.ChangedButton == MouseButton.Left) DragMove();
    }

    private void BtnClose_Click(object sender, RoutedEventArgs e) => Close();

    private void ChkTopmost_Changed(object sender, RoutedEventArgs e)
    {
        Topmost = ChkTopmost.IsChecked == true;
    }

    private void Dispatch(Action<UIDocument> work)
    {
        if (!_handler.TryRaise(_externalEvent, app =>
        {
            try
            {
                var uiDoc = app.ActiveUIDocument;
                if (uiDoc == null) return;
                work(uiDoc);
            }
            catch (Exception ex)
            {
                Dispatcher.Invoke(() => TxtCurrentDetail.Text = $"执行异常：{ex.Message}");
            }
        })) TxtCurrentDetail.Text = StudioText.Pick("Revit 正忙，请稍后重试。","Revit is busy. Try again.");
    }

    private void BtnReadSelected_Click(object sender, RoutedEventArgs e)
    {
        Dispatch(uiDoc =>
        {
            var doc = uiDoc.Document;
            var ids = uiDoc.Selection.GetElementIds();
            if (ids == null || ids.Count == 0)
            {
                Dispatcher.Invoke(() =>
                {
                    _lastSelectedIdsText = string.Empty;
                    TxtSelectedInfo.Text = StudioText.Pick("当前未选中任何构件。","No elements selected.");
                });
                return;
            }

            var idStrings = new List<string>();
            var details = new List<string>();
            foreach (var id in ids)
            {
                idStrings.Add(id.Value.ToString());
                var el = doc.GetElement(id);
                var cat = el?.Category?.Name ?? "未知类别";
                details.Add($"{id.Value} ({cat} · {el?.Name})");
            }

            Dispatcher.Invoke(() =>
            {
                _lastSelectedIdsText = string.Join(Environment.NewLine, idStrings);
                TxtSelectedInfo.Text = $"已选 {ids.Count} 个：" + string.Join("; ", details);
            });
        });
    }

    private void BtnCopySelectedIds_Click(object sender, RoutedEventArgs e)
    {
        if (!string.IsNullOrEmpty(_lastSelectedIdsText))
        {
            Clipboard.SetText(_lastSelectedIdsText);
            StudioUi.Confirm(CopyIds);
            TxtCurrentDetail.Text = StudioText.Pick("已将当前选中构件的 ID 复制到剪贴板。","Selection IDs copied.");
        }
    }

    private void BtnImportIds_Click(object sender, RoutedEventArgs e)
    {
        var dlg = new OpenFileDialog
        {
            Title = "导入包含构件 ID 的 CSV 或文本文件",
            Filter = "CSV / 文本文件 (*.csv;*.txt;*.tsv)|*.csv;*.txt;*.tsv|所有文件 (*.*)|*.*"
        };
        if (dlg.ShowDialog(this) == true)
        {
            TxtRawIds.Text = File.ReadAllText(dlg.FileName);
            ParseIdsFromInput();
        }
    }

    private void BtnParseIds_Click(object sender, RoutedEventArgs e) => ParseIdsFromInput();

    private void ParseIdsFromInput()
    {
        _ids.Clear();
        _visited.Clear();
        _currentIndex = -1;

        _ids.AddRange(Coordination.CoordinationIds.Parse(TxtRawIds.Text ?? string.Empty));
        RefreshListDisplay();
        if (_ids.Count == 0)
        {
            TxtProgress.Text = StudioText.Pick("清单：0 个 ID","0 IDs");
            TxtCurrentDetail.Text = StudioText.Pick("请粘贴纯数字 ID 列或含 Element ID 标签的文本。","Paste IDs or text with Element ID labels.");
        }
        else
        {
            StudioUi.Confirm(ParseList);
            TxtProgress.Text = StudioText.Pick($"清单：共 {_ids.Count} 个 ID",$"{_ids.Count} IDs");
            TxtCurrentDetail.Text = StudioText.Pick($"已提取 {_ids.Count} 个唯一 ID，点击「下一个」开始逐个定位。",$"{_ids.Count} unique IDs. Click Next to locate.");
        }
    }

    private void RefreshListDisplay()
    {
        _suppressListSelect = true;
        LstIds.Items.Clear();
        for (var i = 0; i < _ids.Count; i++)
        {
            var id = _ids[i];
            var mark = _visited.Contains(id) ? "✓" : "○";
            LstIds.Items.Add($"{mark}  [{i + 1:D2}]  ID {id}");
        }
        if (_currentIndex >= 0 && _currentIndex < LstIds.Items.Count)
        {
            LstIds.SelectedIndex = _currentIndex;
            LstIds.ScrollIntoView(LstIds.SelectedItem);
        }
        _suppressListSelect = false;
    }

    private void BtnPrev_Click(object sender, RoutedEventArgs e)
    {
        if (_ids.Count == 0) return;
        _currentIndex = _currentIndex <= 0 ? _ids.Count - 1 : _currentIndex - 1;
        LocateCurrent();
    }

    private void BtnNext_Click(object sender, RoutedEventArgs e)
    {
        if (_ids.Count == 0) return;
        _currentIndex = (_currentIndex + 1) % _ids.Count;
        LocateCurrent();
    }

    private void LstIds_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_suppressListSelect || LstIds.SelectedIndex < 0 || LstIds.SelectedIndex >= _ids.Count) return;
        _currentIndex = LstIds.SelectedIndex;
        LocateCurrent();
    }

    private void LocateCurrent()
    {
        if (_currentIndex < 0 || _currentIndex >= _ids.Count) return;
        var targetVal = _ids[_currentIndex];
        var zoom = ChkZoomTo.IsChecked == true;
        var focus3d = Chk3DFocus.IsChecked == true;
        _suppressListSelect = true;
        try
        {
            if (_visited.Add(targetVal))
                LstIds.Items[_currentIndex] = $"✓  [{_currentIndex+1:D2}]  ID {targetVal}";
            LstIds.SelectedIndex = _currentIndex;
            LstIds.ScrollIntoView(LstIds.SelectedItem);
        }
        finally { _suppressListSelect = false; }
        TxtProgress.Text = $"第 {_currentIndex + 1} / {_ids.Count} 个 · 已查 {_visited.Count}";

        Dispatch(uiDoc =>
        {
            var doc = uiDoc.Document;
            var eid = new ElementId(targetVal);
            var el = doc.GetElement(eid);
            if (el == null)
            {
                Dispatcher.Invoke(() => TxtCurrentDetail.Text = $"ID {targetVal}：当前模型中未找到该构件（可能已被删除或在链接模型中）。");
                return;
            }

            var idList = new List<ElementId> { eid };
            var modeTag = string.Empty;
            if (focus3d && TryFocusIn3DSectionBox(uiDoc, idList))
            {
                modeTag = " · 已切换至 3D 剖面框";
            }
            else
            {
                uiDoc.Selection.SetElementIds(idList);
                if (zoom)
                {
                    try { uiDoc.ShowElements(idList); } catch { }
                }
            }

            var cat = el.Category?.Name ?? "无类别";
            var typeName = doc.GetElement(el.GetTypeId())?.Name ?? el.Name;
            Dispatcher.Invoke(() => TxtCurrentDetail.Text = $"已定位 ID {targetVal}  |  {cat}  |  {typeName}{modeTag}");
        });
    }

    private void BtnFocus3DNow_Click(object sender, RoutedEventArgs e)
    {
        long? currentTarget = (_currentIndex >= 0 && _currentIndex < _ids.Count) ? _ids[_currentIndex] : null;
        Dispatch(uiDoc =>
        {
            var doc = uiDoc.Document;
            var targetIds = new List<ElementId>();
            if (currentTarget.HasValue)
            {
                var eid = new ElementId(currentTarget.Value);
                if (doc.GetElement(eid) != null) targetIds.Add(eid);
            }

            if (targetIds.Count == 0)
            {
                var sel = uiDoc.Selection.GetElementIds();
                if (sel != null) targetIds.AddRange(sel);
            }

            if (targetIds.Count == 0)
            {
                Dispatcher.Invoke(() => TxtCurrentDetail.Text = "请先在清单中定位一个 ID，或在 Revit 中选中构件后再点「3D 剖切」。");
                return;
            }

            if (TryFocusIn3DSectionBox(uiDoc, targetIds))
            {
                Dispatcher.Invoke(() => TxtCurrentDetail.Text = $"已在专属视图「{Focus3DViewName}」中剖切聚焦 {targetIds.Count} 个构件。");
            }
            else
            {
                Dispatcher.Invoke(() => TxtCurrentDetail.Text = "所选图元无三维包围盒（可能为二维注释或视图），无法生成 3D 剖面框。");
            }
        });
    }

    private void BtnSelectAll_Click(object sender, RoutedEventArgs e)
    {
        if (_ids.Count == 0) return;
        var snapshot = _ids.ToList();
        var zoom = ChkZoomTo.IsChecked == true;
        var focus3d = Chk3DFocus.IsChecked == true;

        Dispatch(uiDoc =>
        {
            var doc = uiDoc.Document;
            var valid = new List<ElementId>();
            foreach (var v in snapshot)
            {
                var eid = new ElementId(v);
                if (doc.GetElement(eid) != null) valid.Add(eid);
            }

            if (valid.Count == 0)
            {
                Dispatcher.Invoke(() => TxtCurrentDetail.Text = "清单中的所有 ID 在当前模型中均未找到。");
                return;
            }

            if (focus3d && TryFocusIn3DSectionBox(uiDoc, valid))
            {
                Dispatcher.Invoke(() => TxtCurrentDetail.Text = $"已在 3D 剖面框中全选聚焦 {valid.Count} / {snapshot.Count} 个有效构件。");
                return;
            }

            uiDoc.Selection.SetElementIds(valid);
            if (zoom)
            {
                try { uiDoc.ShowElements(valid); } catch { }
            }

            Dispatcher.Invoke(() => TxtCurrentDetail.Text = $"已在视图中全选 {valid.Count} / {snapshot.Count} 个有效构件。");
        });
    }

    private static bool TryFocusIn3DSectionBox(UIDocument uiDoc, IList<ElementId> elementIds)
    {
        var doc = uiDoc.Document;
        double minX = double.MaxValue, minY = double.MaxValue, minZ = double.MaxValue;
        double maxX = double.MinValue, maxY = double.MinValue, maxZ = double.MinValue;
        var hasBox = false;

        foreach (var id in elementIds)
        {
            var el = doc.GetElement(id);
            var bb = el?.get_BoundingBox(null);
            if (bb == null) continue;
            hasBox = true;
            if (bb.Min.X < minX) minX = bb.Min.X;
            if (bb.Min.Y < minY) minY = bb.Min.Y;
            if (bb.Min.Z < minZ) minZ = bb.Min.Z;
            if (bb.Max.X > maxX) maxX = bb.Max.X;
            if (bb.Max.Y > maxY) maxY = bb.Max.Y;
            if (bb.Max.Z > maxZ) maxZ = bb.Max.Z;
        }

        if (!hasBox) return false;

        var sectionBox = new BoundingBoxXYZ
        {
            Min = new XYZ(minX - SectionBoxPaddingFt, minY - SectionBoxPaddingFt, minZ - SectionBoxPaddingFt),
            Max = new XYZ(maxX + SectionBoxPaddingFt, maxY + SectionBoxPaddingFt, maxZ + SectionBoxPaddingFt)
        };

        View3D? focusView = uiDoc.ActiveView is View3D active &&
            active.Name.Equals(Focus3DViewName, StringComparison.OrdinalIgnoreCase)
            ? active : new FilteredElementCollector(doc)
            .OfClass(typeof(View3D))
            .Cast<View3D>()
            .FirstOrDefault(v => !v.IsTemplate && v.Name.Equals(Focus3DViewName, StringComparison.OrdinalIgnoreCase));

        using (var tr = new Transaction(doc, "DeliverBIM | 3D 剖面框聚焦"))
        {
            tr.Start();
            if (focusView == null)
            {
                var vft = new FilteredElementCollector(doc)
                    .OfClass(typeof(ViewFamilyType))
                    .Cast<ViewFamilyType>()
                    .FirstOrDefault(t => t.ViewFamily == ViewFamily.ThreeDimensional);
                if (vft == null)
                {
                    tr.RollBack();
                    return false;
                }
                focusView = View3D.CreateIsometric(doc, vft.Id);
                try { focusView.Name = Focus3DViewName; } catch { }
            }

            if (focusView.IsLocked)
            {
                try { focusView.Unlock(); } catch { }
            }

            ClashViewBatchService.ApplyBox(focusView,sectionBox);
            if (tr.Commit() != TransactionStatus.Committed) return false;
        }

        try
        {
            if (uiDoc.ActiveView.Id != focusView.Id) uiDoc.ActiveView = focusView;
            uiDoc.Selection.SetElementIds(elementIds);
            ClashReviewService.ZoomToBox(uiDoc,focusView,sectionBox);
            return true;
        }
        catch { return false; }
    }
}
