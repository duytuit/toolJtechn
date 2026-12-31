using ClosedXML.Excel;
using Newtonsoft.Json;
using Oracle.ManagedDataAccess.Client;
using System;
using System.Collections.Generic;
using System.Data;
using System.Drawing;
using System.Drawing.Imaging;
using System.Drawing.Printing;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using System.Windows.Forms;
using ZXing;
using ZXing.Common;
using ZXing.Rendering;

namespace WindowsFormsApp5
{
    public partial class PrintEDP : Form
    {
        private readonly OracleHelper _oracle;
        private readonly List<EdpRequest> _requests = new List<EdpRequest>();
        private readonly List<EdpLabel> _labels = new List<EdpLabel>();
        private List<EdpPrintPage> _printPages = new List<EdpPrintPage>();
        private List<EdpPrintPage> _defaultPrintPages = new List<EdpPrintPage>();
        private readonly HashSet<string> _prioritizedPrintGroups = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        private readonly HashSet<string> _uncheckedPrintGroups = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<string, Bitmap> _barcodeImages = new Dictionary<string, Bitmap>();
        private readonly Queue<string> _barcodeImageOrder = new Queue<string>();
        private readonly CheckedListBox _printGroupSelector = new CheckedListBox();
        private readonly CheckBox _groupByParentSelector = new CheckBox();
        private readonly Label _loadingStatus = new Label();
        private readonly ProgressBar _loadingProgress = new ProgressBar();
        private Form1.LayoutData _template;
        private bool? _splitIntoTwoGroups;
        private bool _isPrinting;
        private const int BarcodeImageCacheCapacity = 128;
        private static readonly TimeSpan WireShelfCacheDuration = TimeSpan.FromMinutes(2);
        private static readonly object WireShelfCacheLock = new object();
        private static readonly Dictionary<string, (string Shelf, DateTime ExpiresAt)> WireShelfCache =
            new Dictionary<string, (string Shelf, DateTime ExpiresAt)>(StringComparer.Ordinal);
        private static readonly object ComponentNameCacheLock = new object();
        private static readonly Dictionary<string, (string Name, DateTime ExpiresAt)> ComponentNameCache =
            new Dictionary<string, (string Name, DateTime ExpiresAt)>(StringComparer.Ordinal);

        public PrintEDP()
        {
            InitializeComponent();
            InitializeLoadingProgress();
            InitializePrintGroupSelector();
            FormClosing += (s, e) => e.Cancel |= _isPrinting;
            FormClosed += (s, e) =>
            {
                foreach (var image in _barcodeImages.Values)
                    image.Dispose();
                _barcodeImages.Clear();
                _barcodeImageOrder.Clear();
            };
            _oracle = new OracleHelper("User Id=JTC_USER;Password=EX;Data Source=192.168.207.14:1521/ORCL;");
            plPriviewPageLotNo.AutoScroll = true;
            plPriviewPageLotNo.Resize += PreviewPanel_Resize;
            plPriviewPageLotNo.Paint += PreviewPanel_Paint;
            LoadTemplate();
        }

        internal static void ClearWireShelfCache()
        {
            lock (WireShelfCacheLock)
                WireShelfCache.Clear();
            lock (ComponentNameCacheLock)
                ComponentNameCache.Clear();
        }

        private void InitializeLoadingProgress()
        {
            _loadingStatus.AutoEllipsis = true;
            _loadingStatus.Location = new Point(6, 155);
            _loadingStatus.Size = new Size(165, 18);
            _loadingStatus.Visible = false;
            panel2.Controls.Add(_loadingStatus);

            _loadingProgress.Location = new Point(6, 175);
            _loadingProgress.Size = new Size(165, 14);
            _loadingProgress.MarqueeAnimationSpeed = 30;
            _loadingProgress.Style = ProgressBarStyle.Marquee;
            _loadingProgress.Visible = false;
            panel2.Controls.Add(_loadingProgress);

            rtbLotNo.Location = new Point(rtbLotNo.Left, 196);
            rtbLotNo.Height -= 37;
        }

        private void InitializePrintGroupSelector()
        {
            groupBox2.Text = "Chọn nhóm cần in";
            _printGroupSelector.CheckOnClick = true;
            _printGroupSelector.Dock = DockStyle.Fill;
            _printGroupSelector.FormattingEnabled = true;
            _printGroupSelector.HorizontalScrollbar = true;
            _printGroupSelector.IntegralHeight = false;
            _printGroupSelector.ItemCheck += PrintGroupSelector_ItemCheck;
            groupBox2.Controls.Add(_printGroupSelector);

            _groupByParentSelector.AutoSize = true;
            _groupByParentSelector.Dock = DockStyle.Top;
            _groupByParentSelector.Text = "Tách nhóm cha + SENSYU";
            _groupByParentSelector.Checked = true;
            _groupByParentSelector.CheckedChanged += GroupByParentSelector_CheckedChanged;
            groupBox2.Controls.Add(_groupByParentSelector);
        }

        private void GroupByParentSelector_CheckedChanged(object sender, EventArgs e)
        {
            if (_labels.Count == 0)
                return;

            try
            {
                RebuildPrintPages();
            }
            catch (Exception ex)
            {
                MessageBox.Show("Không thể cập nhật cách gom nhóm EDP: " + ex.Message);
            }
        }

        private void PrintGroupSelector_ItemCheck(object sender, ItemCheckEventArgs e)
        {
            var group = (PrintGroupOption)_printGroupSelector.Items[e.Index];
            if (e.NewValue == CheckState.Checked)
                _uncheckedPrintGroups.Remove(group.Name);
            else
                _uncheckedPrintGroups.Add(group.Name);

            BeginInvoke((Action)ApplyPrintGroupPriority);
        }

        private void RefreshPrintGroupSelector()
        {
            var groups = _printPages
                .GroupBy(page => GetPrintGroupName(page), StringComparer.OrdinalIgnoreCase)
                .Select(group => new PrintGroupOption
                {
                    Name = group.Key,
                    LabelCount = group.Where(page => !page.IsGroupCover).Sum(page => page.Labels.Count)
                })
                .ToList();
            _printGroupSelector.BeginUpdate();
            _printGroupSelector.ItemCheck -= PrintGroupSelector_ItemCheck;
            try
            {
                _printGroupSelector.Items.Clear();
                foreach (var group in groups)
                    _printGroupSelector.Items.Add(group, !_uncheckedPrintGroups.Contains(group.Name));
            }
            finally
            {
                _printGroupSelector.ItemCheck += PrintGroupSelector_ItemCheck;
                _printGroupSelector.EndUpdate();
            }

            ApplyPrintGroupPriority();
        }

        private void ApplyPrintGroupPriority()
        {
            _prioritizedPrintGroups.Clear();
            foreach (var item in _printGroupSelector.CheckedItems)
                _prioritizedPrintGroups.Add(((PrintGroupOption)item).Name);

            var groupedPages = _defaultPrintPages
                .GroupBy(GetPrintGroupName, StringComparer.OrdinalIgnoreCase)
                .Select(group => new
                {
                    Name = group.Key,
                    Pages = group.ToList()
                })
                .OrderByDescending(group => _prioritizedPrintGroups.Contains(group.Name))
                .ToList();

            _printPages = groupedPages.SelectMany(group => group.Pages).ToList();
            UpdatePreviewScrollSize();
            plPriviewPageLotNo.Invalidate();
        }

        private static string GetPrintGroupName(EdpPrintPage page)
        {
            var groupName = page.PrintGroupName ?? page.GroupName;
            return string.IsNullOrWhiteSpace(groupName) ? "Chưa phân nhóm" : groupName;
        }

        private void SetLoadingProgress(bool isLoading, string status)
        {
            _loadingStatus.Text = status;
            _loadingStatus.Visible = isLoading;
            _loadingProgress.Visible = isLoading;
            btnLoadLotNo.Enabled = !isLoading;
            btnPrintLotNo.Enabled = !isLoading;
            btnExportExcel.Enabled = !isLoading;
            btnOpenCondition.Enabled = !isLoading;
        }

        private void LoadTemplate()
        {
            var filePath = Path.Combine(Conditional.ConfigurationDirectory, "edp.json");
            if (!File.Exists(filePath))
            {
                MessageBox.Show("Không tìm thấy mẫu edp.json: " + filePath);
                return;
            }

            try
            {
                _template = JsonConvert.DeserializeObject<Form1.LayoutData>(File.ReadAllText(filePath));
                if (_template == null || _template.Items == null || _template.PaperWidth.GetValueOrDefault() <= 0 ||
                    _template.PaperHeight.GetValueOrDefault() <= 0)
                    throw new InvalidDataException("Cấu trúc mẫu EDP không hợp lệ.");
            }
            catch (Exception ex)
            {
                _template = null;
                MessageBox.Show("Không thể đọc mẫu EDP: " + ex.Message);
            }
        }

        private async void btnLoadLotNo_Click(object sender, EventArgs e)
        {
            using (var dialog = new OpenFileDialog
            {
                Filter = "Excel files (*.xlsx)|*.xlsx",
                Title = "Chọn file chứa 発注SEQ và ký hiệu EDP"
            })
            {
                if (dialog.ShowDialog(this) != DialogResult.OK)
                    return;

                try
                {
                    var requests = ReadRequests(dialog.FileName);
                    _requests.Clear();
                    _requests.AddRange(requests);
                    _labels.Clear();
                    _printPages.Clear();
                    _defaultPrintPages.Clear();
                    RefreshPrintGroupSelector();
                    rtbLotNo.Lines = _requests
                        .Select(request => request.Sequence + "    " + request.EdpSymbol + "    " +
                            request.Quantity?.ToString(CultureInfo.InvariantCulture) + "    " + request.SoDay)
                        .ToArray();
                    groupBox1.Text = "Thống kê kết quả: " + _requests.Count + " mã";
                    UpdatePreviewScrollSize();
                    plPriviewPageLotNo.Invalidate();

                    try
                    {
                        await LoadEdpDataWithProgressAsync();
                    }
                    catch (Exception ex)
                    {
                        MessageBox.Show("Đã nhập Excel nhưng không thể tải dữ liệu EDP: " + ex.Message);
                    }
                }
                catch (Exception ex)
                {
                    MessageBox.Show("Không thể nhập Excel: " + ex.Message);
                }
            }
        }

        private static List<EdpRequest> ReadRequests(string filePath)
        {
            using (var workbook = new XLWorkbook(filePath))
            {
                var worksheet = workbook.Worksheet(1);
                var firstRow = worksheet.FirstRowUsed();
                if (firstRow == null)
                    throw new InvalidDataException("File Excel không có dữ liệu.");

                var headerColumns = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
                foreach (var cell in firstRow.CellsUsed())
                {
                    var key = NormalizeHeader(cell.GetString());
                    if (!string.IsNullOrEmpty(key))
                        headerColumns[key] = cell.Address.ColumnNumber;
                }

                var sequenceColumn = FindColumn(headerColumns, "発注SEQ", "ORDERSEQ", "ORDERSEQUENCE", "SEQ", "LOT", "LOTNO", "ロット", "ロットNO", "製番");
                var symbolColumn = FindColumn(headerColumns, "EDP記号", "記号EDP", "EDP", "記号", "MARK");
                var quantityColumn = FindColumn(headerColumns, "soluong", "Số lượng", "発注数", "OrderQuantity");
                var soDayColumn = FindColumn(headerColumns, "soday", "SENBAN", "線番");
                var hasHeader = sequenceColumn.HasValue;
                if (!hasHeader && firstRow.Cell(1).GetValue<string>().Any(char.IsLetter))
                    throw new InvalidDataException("Không tìm thấy cột 発注SEQ. File Excel cần có tiêu đề 発注SEQ; ký hiệu EDP có thể dùng tiêu đề EDP hoặc 記号.");

                if (!hasHeader)
                    sequenceColumn = 1;

                var result = new List<EdpRequest>();
                var rows = hasHeader ? worksheet.RowsUsed().Where(row => row.RowNumber() > firstRow.RowNumber()) : worksheet.RowsUsed();
                foreach (var row in rows)
                {
                    var sequence = row.Cell(sequenceColumn.Value).GetFormattedString().Trim();
                    if (string.IsNullOrWhiteSpace(sequence))
                        continue;

                    var symbol = symbolColumn.HasValue
                        ? row.Cell(symbolColumn.Value).GetFormattedString().Trim()
                        : string.Empty;
                    decimal? quantity = null;
                    if (quantityColumn.HasValue)
                    {
                        var cell = row.Cell(quantityColumn.Value);
                        if (!string.IsNullOrWhiteSpace(cell.GetString()))
                        {
                            decimal value;
                            if (!cell.TryGetValue(out value))
                                throw new InvalidDataException("Số lượng không hợp lệ ở dòng " + row.RowNumber() + ".");
                            quantity = value;
                        }
                    }

                    result.Add(new EdpRequest
                    {
                        Sequence = sequence,
                        EdpSymbol = string.IsNullOrWhiteSpace(symbol) ? "I3" : symbol,
                        Quantity = quantity,
                        SoDay = soDayColumn.HasValue
                            ? row.Cell(soDayColumn.Value).GetFormattedString().Trim()
                            : string.Empty
                    });
                }

                if (result.Count == 0)
                    throw new InvalidDataException("Không có 発注SEQ hợp lệ trong file Excel.");

                return result
                    .GroupBy(request => new
                    {
                        Sequence = request.Sequence.ToUpperInvariant(),
                        SoDay = request.SoDay.ToUpperInvariant(),
                        request.Quantity
                    })
                    .Select(group => group.First())
                    .ToList();
            }
        }

        private static int? FindColumn(Dictionary<string, int> columns, params string[] aliases)
        {
            foreach (var alias in aliases)
            {
                int column;
                if (columns.TryGetValue(NormalizeHeader(alias), out column))
                    return column;
            }

            return null;
        }

        private static string NormalizeHeader(string value)
        {
            return (value ?? string.Empty).Trim().Replace(" ", string.Empty).Replace("　", string.Empty).ToUpperInvariant();
        }

        private async Task LoadEdpDataWithProgressAsync()
        {
            SetLoadingProgress(true, "Đang tìm dữ liệu lot...");
            var progress = new Progress<string>(status => _loadingStatus.Text = status);
            var quantityWarnings = new List<string>();
            try
            {
                rtbCanhBaoLotSaiSoLuong.Clear();
                await Task.Run(() => LoadEdpData(progress, quantityWarnings));
                RebuildPrintPages();
            }
            finally
            {
                rtbCanhBaoLotSaiSoLuong.Lines = quantityWarnings.Distinct().ToArray();
                SetLoadingProgress(false, string.Empty);
            }
        }

        private void LoadEdpData(IProgress<string> progress, List<string> quantityWarnings)
        {
            if (_template == null)
                throw new InvalidOperationException("Mẫu edp.json chưa được tải.");
            if (_requests.Count == 0)
                throw new InvalidOperationException("Vui lòng nhập file Excel trước.");

            var sequenceParameters = new List<OracleParameter>();
            var sequenceNames = new List<string>();
            for (var index = 0; index < _requests.Count; index++)
            {
                var name = ":seq" + index;
                sequenceNames.Add(name);
                sequenceParameters.Add(new OracleParameter(name, OracleDbType.Varchar2)
                {
                    Value = _requests[index].Sequence
                });
            }

            var orderSql = @"
                SELECT H10F.製番, H10F.品目C, H10F.発注SEQ, H10F.発注SEQ2, H10F.発注数, H10F.納期
                FROM DFW_H10F H10F
                WHERE H10F.発注SEQ IN (" + string.Join(",", sequenceNames) + ")";
            progress.Report("Đang tra cứu thông tin lot...");
            var orderRows = _oracle.ExecuteDataTable(orderSql, sequenceParameters.ToArray());
            if (orderRows.Rows.Count == 0)
                throw new InvalidOperationException("Không tìm thấy dữ liệu DFW_H10F theo 発注SEQ đã nhập.");

            var requestsBySequence = _requests
                .GroupBy(request => request.Sequence, StringComparer.OrdinalIgnoreCase)
                .ToDictionary(group => group.Key, group => group.ToList(), StringComparer.OrdinalIgnoreCase);
            var eligibleOrders = new List<DataRow>();
            foreach (DataRow orderRow in orderRows.Rows)
            {
                var sequence = GetValue(orderRow, "発注SEQ");
                List<EdpRequest> requests;
                if (!requestsBySequence.TryGetValue(sequence, out requests))
                    continue;

                var oracleQuantity = GetQrValue(orderRow, "発注数");
                decimal orderQuantity;
                var hasOrderQuantity = decimal.TryParse(oracleQuantity, NumberStyles.Number,
                    CultureInfo.InvariantCulture, out orderQuantity);
                var mismatchedQuantities = requests.Where(request => request.Quantity.HasValue &&
                        (!hasOrderQuantity || request.Quantity.Value != orderQuantity))
                    .Select(request => request.Quantity.Value.ToString(CultureInfo.InvariantCulture))
                    .Distinct()
                    .ToList();
                if (mismatchedQuantities.Count > 0)
                {
                    quantityWarnings.Add("Lot " + GetValue(orderRow, "製番") + " (SEQ " + sequence +
                        ") | Excel " + string.Join(", ", mismatchedQuantities) +
                        " | 発注数 " + (string.IsNullOrEmpty(oracleQuantity) ? "(trống)" : oracleQuantity));
                    continue;
                }

                eligibleOrders.Add(orderRow);
            }

            _labels.Clear();
            if (eligibleOrders.Count == 0 && quantityWarnings.Count > 0)
                return;

            var productCodeBySequence = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (var row in eligibleOrders)
            {
                var sequence = GetValue(row, "発注SEQ");
                var productCode = GetValue(row, "品目C");
                if (!string.IsNullOrWhiteSpace(sequence) && !string.IsNullOrWhiteSpace(productCode))
                    productCodeBySequence[sequence] = "3" + productCode;
            }

            var productCodes = productCodeBySequence.Values.Distinct(StringComparer.OrdinalIgnoreCase).ToList();
            if (productCodes.Count == 0)
                throw new InvalidOperationException("Không có 品目C hợp lệ trong dữ liệu DFW_H10F.");

            var productParameters = new List<OracleParameter>();
            var structureConditions = new List<string>();
            foreach (var request in _requests)
            {
                string requestedProductCode;
                if (!productCodeBySequence.TryGetValue(request.Sequence, out requestedProductCode))
                    continue;

                var index = structureConditions.Count;
                var name = ":hin" + index;
                productParameters.Add(new OracleParameter(name, OracleDbType.Varchar2)
                {
                    Value = requestedProductCode
                });
                var condition = "C.HINCD = " + name;
                if (!string.IsNullOrWhiteSpace(request.SoDay))
                {
                    var senbanName = ":senban" + index;
                    condition += " AND TRIM(C.SENBAN) = " + senbanName;
                    productParameters.Add(new OracleParameter(senbanName, OracleDbType.Varchar2)
                    {
                        Value = request.SoDay
                    });
                }
                structureConditions.Add("(" + condition + ")");
            }

            var structureSql = @"
                WITH RequestedComponents AS (
                    SELECT C.HINCD, C.SENBAN, C.MARKNO, C.SENSYU, C.SENTYO, C.SURYO, C.TABA,
                           C.TWIST1, C.TWIST2, C.TWIST3, C.TASCDA, C.TASMEIA, C.TASCDB, C.TASMEIB, C.BIKO,
                           C.NOUKI, C.KAWAA, C.KAWAB, C.GUMCDA, C.GUMCDB, C.JOINTGA, C.JOINTGB,
                           C.INFOMEIA1, C.INFOMEIA2, C.INFOMEIB1, C.INFOMEIB2, C.WUTIA, C.WUTIB, C.JUN
                    FROM TDCJSIJI C
                    WHERE " + string.Join(" OR ", structureConditions) + @"
                ),
                ComponentParts AS (
                    SELECT DISTINCT TRIM(PartCode) AS PartCode
                    FROM (
                        SELECT TASCDA AS PartCode FROM RequestedComponents
                        UNION ALL
                        SELECT GUMCDA AS PartCode FROM RequestedComponents
                        UNION ALL
                        SELECT TASCDB AS PartCode FROM RequestedComponents
                        UNION ALL
                        SELECT GUMCDB AS PartCode FROM RequestedComponents
                    )
                    WHERE TRIM(PartCode) IS NOT NULL
                ),
                ShelfLocations AS (
                    SELECT TRIM(Z.品目K) || TRIM(Z.品目C) AS PartCode,
                           MAX(TRIM(Z.棚番)) AS ShelfNumber
                    FROM TAD_Z60M Z
                    INNER JOIN ComponentParts P
                        ON P.PartCode = TRIM(Z.品目K) || TRIM(Z.品目C)
                    WHERE TRIM(Z.場所C) = '1510'
                    GROUP BY TRIM(Z.品目K) || TRIM(Z.品目C)
                )
                SELECT C.HINCD, C.SENBAN, C.MARKNO, C.SENSYU, C.SENTYO, C.SURYO, C.TABA,
                       C.TWIST1, C.TWIST2, C.TWIST3, C.TASCDA, C.TASMEIA, C.TASCDB, C.TASMEIB, C.BIKO,
                       C.NOUKI, C.KAWAA, C.KAWAB, C.GUMCDA, C.GUMCDB, C.JOINTGA, C.JOINTGB,
                       C.INFOMEIA1, C.INFOMEIA2, C.INFOMEIB1, C.INFOMEIB2, C.WUTIA, C.WUTIB, C.JUN,
                       TA.ShelfNumber AS ShelfTerminalA, GA.ShelfNumber AS ShelfSleeveA,
                       TB.ShelfNumber AS ShelfTerminalB, GB.ShelfNumber AS ShelfSleeveB
                FROM RequestedComponents C
                LEFT JOIN ShelfLocations TA ON TA.PartCode = TRIM(C.TASCDA)
                LEFT JOIN ShelfLocations GA ON GA.PartCode = TRIM(C.GUMCDA)
                LEFT JOIN ShelfLocations TB ON TB.PartCode = TRIM(C.TASCDB)
                LEFT JOIN ShelfLocations GB ON GB.PartCode = TRIM(C.GUMCDB)";
            progress.Report("Đang tải cấu thành và vị trí kệ...");
            var structureRows = _oracle.ExecuteDataTable(structureSql, productParameters.ToArray());
            var wireShelves = LoadWireShelves(structureRows);
            var componentNames = LoadComponentNames(structureRows);
            var structuresByProduct = structureRows.Rows.Cast<DataRow>()
                .GroupBy(row => GetValue(row, "HINCD"), StringComparer.OrdinalIgnoreCase)
                .ToDictionary(group => group.Key, group => group.ToList(), StringComparer.OrdinalIgnoreCase);

            progress.Report("Đang xử lý dữ liệu EDP...");
            foreach (var orderRow in eligibleOrders)
            {
                var sequence = GetValue(orderRow, "発注SEQ");
                string productCode;
                List<EdpRequest> requests;
                if (!productCodeBySequence.TryGetValue(sequence, out productCode) ||
                    !requestsBySequence.TryGetValue(sequence, out requests))
                    continue;

                List<DataRow> componentRows;
                if (!structuresByProduct.TryGetValue(productCode, out componentRows))
                    continue;

                foreach (var request in requests.GroupBy(item => item.SoDay, StringComparer.OrdinalIgnoreCase)
                    .Select(group => group.First()))
                {
                    foreach (var component in componentRows)
                    {
                        if (!string.IsNullOrWhiteSpace(request.SoDay) &&
                            !string.Equals(GetValue(component, "SENBAN"), request.SoDay, StringComparison.OrdinalIgnoreCase))
                            continue;

                        wireShelves.TryGetValue(GetWireShelfCode(component), out var wireShelf);
                        _labels.Add(CreateLabel(orderRow, component, productCode, request, wireShelf, componentNames));
                    }
                }
            }

            if (_labels.Count == 0 && quantityWarnings.Count == 0)
                throw new InvalidOperationException("Đã tìm thấy DFW_H10F nhưng không có cấu thành tương ứng trong TDCJSIJI.");

        }

        private void RebuildPrintPages(bool? splitIntoTwoGroups = null)
        {
            _printPages.Clear();
            var groups = Conditional.LoadPrintGroups(Conditional.ConfigurationDirectory);
            var settings = Conditional.LoadAutomaticSettings(Conditional.ConfigurationDirectory);
            var splitMode = splitIntoTwoGroups ?? _splitIntoTwoGroups ?? settings.SplitIntoTwoGroups;
            _splitIntoTwoGroups = splitMode;
            _printPages = BuildPrintPages(_labels, groups, settings.MinimumOrderQuantity, splitMode,
                _groupByParentSelector.Checked,
                decimal.ToInt32(settings.MinimumBundleQuantity),
                decimal.ToInt32(settings.MaximumBundleQuantity));
            _defaultPrintPages = new List<EdpPrintPage>(_printPages);
            groupBox1.Text = splitMode
                ? "Thống kê: Máy nhỏ " + _printPages.Where(page => page.GroupName == "Máy nhỏ").Sum(page => page.Labels.Count) +
                    " / Tự động " + _printPages.Where(page => page.GroupName == "Tự động").Sum(page => page.Labels.Count) +
                    " EDP / " + _printPages.Count + " trang"
                : "Thống kê kết quả: " + _printPages.Sum(page => page.Labels.Count) + " EDP / " + _printPages.Count + " trang";
            RefreshPrintGroupSelector();
            UpdatePreviewScrollSize();
            plPriviewPageLotNo.Invalidate();
        }

        private static List<EdpPrintPage> BuildPrintPages(List<EdpLabel> labels, List<Conditional.ConditionData> groups,
            decimal automaticMinimumQuantity, bool splitIntoTwoGroups, bool groupByParent,
            int minimumBundleQuantity, int maximumBundleQuantity)
        {
            var pages = new List<EdpPrintPage>();
            foreach (var label in labels)
            {
                label.MatchedCondition = string.Empty;
                label.IsAutomatic = false;
            }

            if (splitIntoTwoGroups)
            {
                foreach (var isAutomatic in new[] { false, true })
                {
                    var categoryName = isAutomatic ? "Tự động" : "Máy nhỏ";
                    var categoryLabels = labels.Where(label =>
                        MeetsAutomaticQuantity(label, automaticMinimumQuantity) == isAutomatic).ToList();
                    foreach (var label in categoryLabels)
                        label.IsAutomatic = isAutomatic;
                    AddGroupPages(pages, categoryName, categoryLabels,
                        minimumBundleQuantity, maximumBundleQuantity);
                }
            }
            else
            {
                var remaining = new List<EdpLabel>(labels);
                var labelsByParent = new Dictionary<string, List<EdpLabel>>(StringComparer.OrdinalIgnoreCase);
                var labelsByMachine = new Dictionary<string, List<EdpLabel>>(StringComparer.OrdinalIgnoreCase);
                var parentOrder = groups.Select(condition => condition.ParentName)
                    .Where(name => !string.IsNullOrWhiteSpace(name))
                    .Distinct(StringComparer.OrdinalIgnoreCase)
                    .ToList();
                var orderedGroups = groups.OrderByDescending(condition => condition.IsAutomatic)
                    .ThenByDescending(condition => condition.HasPairedTerminalSleeveConditions).ToList();
                // Try the other terminal only after the normal rules have run for every group.
                foreach (var useUnpairedTerminal in new[] { false, true })
                {
                    foreach (var group in orderedGroups)
                    {
                        var isHashWireGroup = string.Equals(group.ParentName, "day_#", StringComparison.OrdinalIgnoreCase);
                        var requiresMinimumQuantity = group.IsAutomatic && !isHashWireGroup;
                        Func<string, string, string, string, string, string, int> matchPriority = group.GetLabelMatchPriority;
                        if (useUnpairedTerminal)
                            matchPriority = group.GetUnpairedTerminalMatchPriority;

                        var matched = remaining.Where(label => !requiresMinimumQuantity ||
                            MeetsAutomaticQuantity(label, automaticMinimumQuantity)).Select(label => new
                        {
                            Label = label,
                            Priority = matchPriority(label.Get("SENBAN"), label.Get("SENSYU"), label.Get("TASCDA"),
                                label.Get("TASCDB"), label.Get("GUMCDA"), label.Get("GUMCDB"))
                        }).Where(match => match.Priority >= 0).OrderBy(match => match.Priority).ToList();

                        foreach (var match in matched)
                        {
                            var label = match.Label;
                            label.IsAutomatic = requiresMinimumQuantity;
                            label.MatchedCondition = group.GetMatchCategory(match.Priority);
                            if (requiresMinimumQuantity)
                                label.MatchedCondition = "発注数 >= " + automaticMinimumQuantity.ToString(
                                    System.Globalization.CultureInfo.InvariantCulture) + " + " + label.MatchedCondition;
                        }
                        List<EdpLabel> parentLabels;
                        if (!labelsByParent.TryGetValue(group.ParentName, out parentLabels))
                        {
                            parentLabels = new List<EdpLabel>();
                            labelsByParent.Add(group.ParentName, parentLabels);
                        }
                        parentLabels.AddRange(matched.Select(match => match.Label));
                        List<EdpLabel> machineLabels;
                        if (!labelsByMachine.TryGetValue(group.Name, out machineLabels))
                        {
                            machineLabels = new List<EdpLabel>();
                            labelsByMachine.Add(group.Name, machineLabels);
                        }
                        machineLabels.AddRange(matched.Select(match => match.Label));
                        var assigned = new HashSet<EdpLabel>(matched.Select(match => match.Label));
                        remaining.RemoveAll(label => assigned.Contains(label));
                    }
                }

                if (groupByParent)
                {
                    foreach (var parentName in parentOrder)
                    {
                        List<EdpLabel> parentLabels;
                        if (!labelsByParent.TryGetValue(parentName, out parentLabels))
                            continue;

                        AddGroupPagesByWireType(pages, parentName, parentLabels,
                            minimumBundleQuantity, maximumBundleQuantity, parentName);
                    }
                }
                else
                {
                    foreach (var group in groups)
                    {
                        List<EdpLabel> machineLabels;
                        if (!labelsByMachine.TryGetValue(group.Name, out machineLabels))
                            continue;

                        if (group.GroupBySensyu)
                            AddGroupPagesByWireType(pages, group.Name, machineLabels,
                                minimumBundleQuantity, maximumBundleQuantity, group.Name);
                        else
                            AddGroupPages(pages, group.Name, machineLabels,
                                minimumBundleQuantity, maximumBundleQuantity);
                    }
                }

                AddGroupPagesByWireType(pages, "Chưa phân nhóm", remaining,
                    minimumBundleQuantity, maximumBundleQuantity);
            }
            return pages;
        }

        private static bool MeetsAutomaticQuantity(EdpLabel label, decimal minimumQuantity)
        {
            return label.TryGetOrderQuantity(out var quantity) && quantity >= minimumQuantity;
        }

        private static IEnumerable<EdpLabel> SplitOrderQuantity(EdpLabel label,
            int minimumBundleQuantity, int maximumBundleQuantity)
        {
            if (!label.TryGetOrderQuantity(out var quantity) ||
                quantity < 0 ||
                quantity < minimumBundleQuantity ||
                quantity <= maximumBundleQuantity)
            {
                yield return label.CopyWithOrderQuantity(quantity);
                yield break;
            }

            var wholeQuantity = decimal.ToInt32(quantity);
            if (quantity != wholeQuantity)
            {
                yield return label.CopyWithOrderQuantity(quantity);
                yield break;
            }

            var bundleCount = (wholeQuantity + maximumBundleQuantity - 1) / maximumBundleQuantity;
            bundleCount = Math.Max(1, bundleCount);

            var bundleQuantity = wholeQuantity / bundleCount;
            var remainder = wholeQuantity - bundleQuantity * bundleCount;

            if (bundleCount > 1 && bundleQuantity < minimumBundleQuantity)
            {
                yield return label.CopyWithOrderQuantity(wholeQuantity);
                yield break;
            }

            for (var index = 0; index < bundleCount; index++)
            {
                var quantityInBundle = bundleQuantity + (index < remainder ? 1 : 0);
                yield return label.CopyWithOrderQuantity(quantityInBundle);
            }
        }

        private static void AddGroupPages(List<EdpPrintPage> pages, string groupName, List<EdpLabel> labels,
            int minimumBundleQuantity, int maximumBundleQuantity, string printGroupName = null)
        {
            if (labels.Count == 0)
                return;

            printGroupName = printGroupName ?? groupName;
            var printLabels = labels.SelectMany(label =>
                SplitOrderQuantity(label, minimumBundleQuantity, maximumBundleQuantity)).ToList();
            if (!string.IsNullOrEmpty(groupName))
                pages.Add(new EdpPrintPage
                {
                    GroupName = groupName,
                    PrintGroupName = printGroupName,
                    IsGroupCover = true
                });

            for (var first = 0; first < printLabels.Count; first += 5)
                pages.Add(new EdpPrintPage
                {
                    GroupName = groupName,
                    PrintGroupName = printGroupName,
                    Labels = printLabels.Skip(first).Take(5).ToList()
                });
        }

        private static void AddGroupPagesByWireType(List<EdpPrintPage> pages, string groupName, List<EdpLabel> labels,
            int minimumBundleQuantity, int maximumBundleQuantity, string printGroupName = null)
        {
            var orderedLabels = labels
                .GroupBy(label => label.Get("SENSYU"), StringComparer.Ordinal)
                .OrderBy(group => group.Key, StringComparer.Ordinal)
                .SelectMany(group => group
                    .Select(label => new
                    {
                        Label = label,
                        PairSortKey = GetWirePairSortKey(label)
                    })
                    .OrderBy(item => item.PairSortKey, StringComparer.OrdinalIgnoreCase)
                    .Select(item => item.Label))
                .ToList();
            AddGroupPages(pages, groupName, orderedLabels, minimumBundleQuantity, maximumBundleQuantity, printGroupName);
        }

        private static string GetWirePairSortKey(EdpLabel label)
        {
            var pairKeys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            AddWirePairSortKey(pairKeys, label.Get("GUMCDA"), label.Get("TASCDA"));
            AddWirePairSortKey(pairKeys, label.Get("GUMCDB"), label.Get("TASCDB"));

            var orderedPairs = pairKeys
                .OrderBy(pair => pair, StringComparer.OrdinalIgnoreCase)
                .ToList();

            return orderedPairs.Count == 0
                ? string.Empty
                : string.Join("\u001F", orderedPairs);
        }

        private static void AddWirePairSortKey(ISet<string> pairKeys, string sleeve, string terminal)
        {
            var normalizedSleeve = NormalizeWirePairCode(sleeve);
            var normalizedTerminal = NormalizeWirePairCode(terminal);
            if (normalizedSleeve.Length == 0 ||
                normalizedTerminal.Length == 0 ||
                string.Equals(normalizedSleeve, "J", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(normalizedTerminal, "J", StringComparison.OrdinalIgnoreCase))
                return;

            pairKeys.Add(normalizedSleeve + "\u001E" + normalizedTerminal);
        }

        private static string NormalizeWirePairCode(string value)
        {
            var normalized = new string((value ?? string.Empty)
                .Where(character => !char.IsWhiteSpace(character))
                .Select(char.ToUpperInvariant)
                .ToArray());
            return string.Equals(normalized, "-", StringComparison.Ordinal) ? string.Empty : normalized;
        }

        private static string GetWireShelfCode(DataRow component)
        {
            return GetValue(component, "SENSYU").Replace(" ", string.Empty);
        }

        private Dictionary<string, string> LoadWireShelves(DataTable components)
        {
            var wireCodes = components.Rows.Cast<DataRow>()
                .Select(GetWireShelfCode)
                .Where(code => code.Length > 0)
                .Distinct(StringComparer.Ordinal)
                .ToList();
            var shelves = new Dictionary<string, string>(StringComparer.Ordinal);

            lock (WireShelfCacheLock)
            {
                var now = DateTime.UtcNow;
                foreach (var code in WireShelfCache.Where(entry => entry.Value.ExpiresAt <= now)
                    .Select(entry => entry.Key).ToList())
                    WireShelfCache.Remove(code);

                var missingCodes = wireCodes.Where(code => !WireShelfCache.ContainsKey(code)).ToList();
                const int batchSize = 1000;
                for (var start = 0; start < missingCodes.Count; start += batchSize)
                {
                    var batch = missingCodes.Skip(start).Take(batchSize).ToList();
                    var parameters = batch.Select((code, index) => new OracleParameter(
                        ":wire" + index, OracleDbType.Varchar2) { Value = code }).ToArray();
                    const string wireCodeSql = "REPLACE(Z.品目K || Z.品目C, ' ', '')";
                    var sql = @"
                        SELECT " + wireCodeSql + @" AS WireCode, MAX(TRIM(Z.棚番)) AS ShelfNumber
                        FROM JTC_USER.TAD_Z60M Z
                        WHERE TRIM(Z.場所C) = '1510'
                          AND " + wireCodeSql + " IN (" + string.Join(", ", parameters.Select(parameter => parameter.ParameterName)) + @")
                        GROUP BY " + wireCodeSql;
                    var rows = _oracle.ExecuteDataTable(sql, parameters);
                    var locations = rows.Rows.Cast<DataRow>().ToDictionary(
                        row => GetValue(row, "WireCode"), row => GetValue(row, "ShelfNumber"), StringComparer.Ordinal);
                    var expiresAt = DateTime.UtcNow.Add(WireShelfCacheDuration);
                    foreach (var code in batch)
                        WireShelfCache[code] = (locations.TryGetValue(code, out var shelf) ? shelf : string.Empty, expiresAt);
                }

                foreach (var code in wireCodes)
                    shelves.Add(code, WireShelfCache[code].Shelf);
            }

            return shelves;
        }

        private Dictionary<string, string> LoadComponentNames(DataTable components)
        {
            var partCodes = components.Rows.Cast<DataRow>()
                .SelectMany(row => new[] { GetDisplayCode(row, "TASCDA"), GetDisplayCode(row, "TASCDB"),
                    GetDisplayCode(row, "GUMCDA"), GetDisplayCode(row, "GUMCDB") })
                .Select(code => (code ?? string.Empty).Trim())
                .Where(code => code.Length > 0)
                .Distinct(StringComparer.Ordinal)
                .ToList();
            var names = new Dictionary<string, string>(StringComparer.Ordinal);

            lock (ComponentNameCacheLock)
            {
                var now = DateTime.UtcNow;
                foreach (var code in ComponentNameCache.Where(entry => entry.Value.ExpiresAt <= now)
                    .Select(entry => entry.Key).ToList())
                    ComponentNameCache.Remove(code);

                var missingCodes = partCodes.Where(code => !ComponentNameCache.ContainsKey(code)).ToList();
                const int batchSize = 1000;
                for (var start = 0; start < missingCodes.Count; start += batchSize)
                {
                    var batch = missingCodes.Skip(start).Take(batchSize).ToList();
                    var parameters = batch.Select((code, index) => new OracleParameter(
                        ":part" + index, OracleDbType.Varchar2) { Value = code }).ToArray();
                    var sql = @"
                        SELECT TRIM(M.品目C) AS PartCode, MAX(TRIM(M.品目名3)) AS PartName
                        FROM JTC_USER.DFW_M40M M
                        WHERE TRIM(M.品目C) IN (" + string.Join(", ", parameters.Select(parameter => parameter.ParameterName)) + @")
                        GROUP BY TRIM(M.品目C)";
                    var rows = _oracle.ExecuteDataTable(sql, parameters);
                    var foundNames = rows.Rows.Cast<DataRow>().ToDictionary(
                        row => GetValue(row, "PartCode"), row => GetValue(row, "PartName"), StringComparer.Ordinal);
                    var expiresAt = DateTime.UtcNow.Add(WireShelfCacheDuration);
                    foreach (var code in batch)
                        ComponentNameCache[code] = (foundNames.TryGetValue(code, out var name) ? name : string.Empty, expiresAt);
                }

                foreach (var code in partCodes)
                    names[code] = ComponentNameCache[code].Name;
            }

            return names;
        }

        private static EdpLabel CreateLabel(DataRow orderRow, DataRow component, string productCode, EdpRequest request,
            string wireShelf, Dictionary<string, string> componentNames)
        {
            string terminalNameA, terminalNameB, sleeveNameA, sleeveNameB;
            componentNames.TryGetValue(GetDisplayCode(component, "TASCDA").Trim(), out terminalNameA);
            componentNames.TryGetValue(GetDisplayCode(component, "TASCDB").Trim(), out terminalNameB);
            componentNames.TryGetValue(GetDisplayCode(component, "GUMCDA").Trim(), out sleeveNameA);
            componentNames.TryGetValue(GetDisplayCode(component, "GUMCDB").Trim(), out sleeveNameB);
            var excelQuantityText = request.Quantity?.ToString(CultureInfo.InvariantCulture) ?? GetQrValue(orderRow, "発注数");
            var actualQuantity = excelQuantityText;
            var orderQuantity = CalculateOrderQuantity(excelQuantityText, GetValue(component, "SURYO"));
            var values = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                ["LotNumber"] = GetValue(orderRow, "製番"),
                ["OrderSequence"] = GetValue(orderRow, "発注SEQ"),
                ["OrderQuantity"] = orderQuantity,
                ["SplitOrderQuantity"] = orderQuantity,
                ["ActualQuantity"] = actualQuantity,
                ["ProductCode"] = productCode,
                ["QrContent"] = BuildQrContent(orderRow, component, productCode, orderQuantity),
                ["ProductCodePrefix"] = string.IsNullOrEmpty(productCode) ? string.Empty : productCode.Substring(0, 1),
                ["ProductCodeBody"] = string.IsNullOrEmpty(productCode) ? string.Empty : productCode.Substring(1),
                ["EdpSymbol"] = request.EdpSymbol,
                ["SENBAN"] = GetValue(component, "SENBAN"),
                ["MARKNO"] = GetValue(component, "MARKNO"),
                ["SENSYU"] = GetDisplayCode(component, "SENSYU"),
                ["ShelfWire"] = wireShelf ?? string.Empty,
                ["SENTYO"] = GetValue(component, "SENTYO"),
                ["SURYO"] = GetValue(component, "SURYO"),
                ["TABA"] = GetValue(component, "TABA"),
                ["TWIST1"] = GetValue(component, "TWIST1"),
                ["TWIST2"] = GetValue(component, "TWIST2"),
                ["TWIST3"] = GetValue(component, "TWIST3"),
                ["TASCDA"] = GetDisplayCode(component, "TASCDA"),
                ["TASCDAName"] = terminalNameA ?? string.Empty,
                ["TASMEIA"] = GetValue(component, "TASMEIA"),
                ["TASCDB"] = GetDisplayCode(component, "TASCDB"),
                ["TASCDBName"] = terminalNameB ?? string.Empty,
                ["TASMEIB"] = GetValue(component, "TASMEIB"),
                ["KAWAA"] = GetValue(component, "KAWAA"),
                ["KAWAB"] = GetValue(component, "KAWAB"),
                ["GUMCDA"] = GetDisplayCode(component, "GUMCDA"),
                ["GUMCDAName"] = sleeveNameA ?? string.Empty,
                ["GUMCDB"] = GetDisplayCode(component, "GUMCDB"),
                ["GUMCDBName"] = sleeveNameB ?? string.Empty,
                ["JOINTGA"] = GetValue(component, "JOINTGA"),
                ["JOINTGB"] = GetValue(component, "JOINTGB"),
                ["ShelfTerminalA"] = GetValue(component, "ShelfTerminalA"),
                ["ShelfSleeveA"] = GetValue(component, "ShelfSleeveA"),
                ["ShelfTerminalB"] = GetValue(component, "ShelfTerminalB"),
                ["ShelfSleeveB"] = GetValue(component, "ShelfSleeveB"),
                ["DueDate"] = GetDueDate(orderRow),
                ["ProcessingA"] = string.Join(Environment.NewLine,
                    new[] { GetValue(component, "INFOMEIA1"), GetValue(component, "INFOMEIA2") }
                        .Where(value => !string.IsNullOrWhiteSpace(value))),
                ["ProcessingB"] = string.Join(Environment.NewLine,
                    new[] { GetValue(component, "INFOMEIB1"), GetValue(component, "INFOMEIB2") }
                        .Where(value => !string.IsNullOrWhiteSpace(value))),
                ["WUTIA"] = GetValue(component, "WUTIA"),
                ["WUTIB"] = GetValue(component, "WUTIB"),
                ["JUN"] = GetValue(component, "JUN"),
                ["BIKO"] = GetValue(component, "BIKO")
            };
            return new EdpLabel(values);
        }

        private static string BuildQrContent(DataRow orderRow, DataRow component, string productCode, string orderQuantity)
        {
            // QR uses complete database codes, before removing display prefixes.
            // The last two fields are reserved and remain empty, as in the sample.
            return string.Join(",", new[]
            {
                GetQrValue(component, "SENTYO"),
                GetQrValue(component, "KAWAA"),
                GetQrValue(component, "KAWAB"),
                orderQuantity,
                GetQrValue(orderRow, "発注SEQ"),
                GetQrValue(orderRow, "発注SEQ2"),
                (productCode ?? string.Empty).Trim(),
                GetQrValue(component, "SENBAN"),
                GetQrValue(component, "SENSYU"),
                GetQrValue(component, "TASCDA"),
                GetQrValue(component, "GUMCDA"),
                GetQrValue(component, "TASCDB"),
                GetQrValue(component, "GUMCDB"),
                GetQrValue(component, "MARKNO"),
                string.Empty
            });
        }

        private static string GetQrValue(DataRow row, string columnName)
        {
            return row.Table.Columns.Contains(columnName) && row[columnName] != DBNull.Value
                ? Convert.ToString(row[columnName], System.Globalization.CultureInfo.InvariantCulture).Trim()
                : string.Empty;
        }

        private static string GetDisplayCode(DataRow component, string columnName)
        {
            var value = GetValue(component, columnName);
            return value.Length > 0 ? value.Substring(1) : string.Empty;
        }

        private static string GetDueDate(DataRow orderRow)
        {
            if (orderRow.Table.Columns.Contains("納期") && orderRow["納期"] is DateTime)
                return ((DateTime)orderRow["納期"]).ToString("yy/MM/dd");

            var value = GetValue(orderRow, "納期");
            DateTime date;
            return DateTime.TryParseExact(value,
                new[] { "yyyyMMdd", "yyyy/MM/dd", "yyyy-MM-dd", "yy/MM/dd", "yyMMdd" },
                System.Globalization.CultureInfo.InvariantCulture,
                System.Globalization.DateTimeStyles.None, out date)
                ? date.ToString("yy/MM/dd")
                : value;
        }

        private static string GetValue(DataRow row, string columnName)
        {
            return row.Table.Columns.Contains(columnName) && row[columnName] != DBNull.Value
                ? Convert.ToString(row[columnName]).Trim()
                : string.Empty;
        }

        private static string CalculateOrderQuantity(string excelQuantityText, string suryoText)
        {
            decimal excelQuantity;
            decimal suryo;
            if (!decimal.TryParse(excelQuantityText, NumberStyles.Number, CultureInfo.InvariantCulture, out excelQuantity) ||
                !decimal.TryParse(suryoText, NumberStyles.Number, CultureInfo.InvariantCulture, out suryo) ||
                suryo < 0)
                return excelQuantityText;

            return (excelQuantity * suryo).ToString("0.################", CultureInfo.InvariantCulture);
        }


        private async void btnExportExcel_Click(object sender, EventArgs e)
        {
            try
            {
                if (_labels.Count == 0)
                    await LoadEdpDataWithProgressAsync();
                else
                    RebuildPrintPages();

                using (var dialog = new SaveFileDialog
                {
                    Filter = "Excel files (*.xlsx)|*.xlsx",
                    DefaultExt = "xlsx",
                    AddExtension = true,
                    FileName = "EDP_KetQuaDieuKien.xlsx",
                    Title = "Xuất kết quả áp dụng điều kiện"
                })
                {
                    if (dialog.ShowDialog(this) != DialogResult.OK)
                        return;

                    SaveConditionResults(_printPages, dialog.FileName);
                    MessageBox.Show("Đã xuất " + _printPages.Sum(page => page.Labels.Count) +
                        " EDP / " + _printPages.Count + " trang in.");
                }
            }
            catch (Exception ex)
            {
                MessageBox.Show("Không thể xuất Excel kết quả điều kiện: " + ex.Message);
            }
        }

        private static void SaveConditionResults(List<EdpPrintPage> pages, string filePath)
        {
            var details = new DataTable();
            details.Columns.Add("STT", typeof(int));
            details.Columns.Add("Nhóm");
            details.Columns.Add("Điều kiện khớp");
            details.Columns.Add("Trang in", typeof(int));
            details.Columns.Add("Vị trí trên trang", typeof(int));
            var fields = new[]
            {
                new[] { "発注SEQ", "OrderSequence" }, new[] { "Ký hiệu EDP", "EdpSymbol" },
                new[] { "品番", "ProductCode" }, new[] { "線番 (soday)", "SENBAN" },
                new[] { "Loại dây", "SENSYU" }, new[] { "Kệ dây", "ShelfWire" }, new[] { "Chiều dài", "SENTYO" },
                new[] { "Số lượng sau tách EDP", "SplitOrderQuantity" },
                new[] { "SURYO (TDCJSIJI)", "SURYO" },
                new[] { "Số lượng thực tế", "ActualQuantity" },
                new[] { "束", "TABA" },
                new[] { "Cos A", "TASCDA" }, new[] { "Cos B", "TASCDB" },
                new[] { "Gôm A", "GUMCDA" }, new[] { "Gôm B", "GUMCDB" },
                new[] { "G A", "JOINTGA" }, new[] { "G B", "JOINTGB" },
                new[] { "Kệ cos A", "ShelfTerminalA" }, new[] { "Kệ cos B", "ShelfTerminalB" },
                new[] { "Kệ gôm A", "ShelfSleeveA" }, new[] { "Kệ gôm B", "ShelfSleeveB" },
                new[] { "Tuốt vỏ A", "KAWAA" }, new[] { "Tuốt vỏ B", "KAWAB" },
                new[] { "Xử lý A", "ProcessingA" }, new[] { "Xử lý B", "ProcessingB" },
                new[] { "納期", "DueDate" }, new[] { "備考", "BIKO" },
                new[] { "Nội dung QR", "QrContent" }
            };
            foreach (var field in fields)
                details.Columns.Add(field[0]);

            var printPages = new DataTable();
            printPages.Columns.Add("Trang in", typeof(int));
            printPages.Columns.Add("Nhóm");
            printPages.Columns.Add("Loại trang");
            printPages.Columns.Add("Số EDP", typeof(int));

            for (var pageIndex = 0; pageIndex < pages.Count; pageIndex++)
            {
                var page = pages[pageIndex];
                var groupName = page.GroupName ?? "Không áp dụng nhóm";
                printPages.Rows.Add(pageIndex + 1, groupName,
                    page.IsGroupCover ? "Trang tên nhóm" : "Trang EDP", page.Labels.Count);

                for (var slot = 0; slot < page.Labels.Count; slot++)
                {
                    var label = page.Labels[slot];
                    var values = new List<object>
                    {
                        details.Rows.Count + 1, groupName, label.MatchedCondition,
                        pageIndex + 1, slot + 1
                    };
                    values.AddRange(fields.Select(field => (object)label.Get(field[1])));
                    details.Rows.Add(values.ToArray());
                }
            }

            using (var workbook = new XLWorkbook())
            {
                var resultSheet = workbook.Worksheets.Add("Kết quả điều kiện");
                resultSheet.Cell(1, 1).InsertTable(details, "EdpConditionResults", true);
                resultSheet.SheetView.FreezeRows(1);
                resultSheet.SheetView.FreezeColumns(2);
                resultSheet.Columns().AdjustToContents(10, 35);
                // Keep identifiers as text, including leading zeroes and long codes.
                resultSheet.Range(2, 6, Math.Max(2, details.Rows.Count + 1), details.Columns.Count)
                    .Style.NumberFormat.Format = "@";
                for (var index = 0; index < fields.Length; index++)
                {
                    if (fields[index][1] == "ProcessingA" || fields[index][1] == "ProcessingB")
                        resultSheet.Column(index + 6).Style.Alignment.WrapText = true;
                }
                resultSheet.Rows().AdjustToContents();

                var pageSheet = workbook.Worksheets.Add("Trang in");
                pageSheet.Cell(1, 1).InsertTable(printPages, "EdpPrintPages", true);
                pageSheet.SheetView.FreezeRows(1);
                pageSheet.Columns().AdjustToContents(10, 35);
                workbook.SaveAs(filePath);
            }
        }

        private async void btnPrintLotNo_Click(object sender, EventArgs e)
        {
            try
            {
                if (_labels.Count == 0)
                    await LoadEdpDataWithProgressAsync();
                else
                    RebuildPrintPages();

                if (_printPages.Count == 0)
                    return;

                var selectedPages = _printPages
                    .Where(page => _prioritizedPrintGroups.Contains(GetPrintGroupName(page)))
                    .ToList();
                if (selectedPages.Count == 0)
                {
                    MessageBox.Show(this, "Vui lòng tích ít nhất một nhóm cần in.");
                    return;
                }
                if (selectedPages.Any(page => !page.IsGroupCover))
                {
                    var layoutError = GetLayoutFitError();
                    if (layoutError != null)
                    {
                        MessageBox.Show(this, layoutError + " Hãy chỉnh lại kích thước hoặc vị trí trong Form1 trước khi in.");
                        return;
                    }
                }

                PrinterSettings printerSettings;
                using (var dialog = new PrintDialog())
                {
                    if (dialog.ShowDialog(this) != DialogResult.OK)
                        return;

                    printerSettings = dialog.PrinterSettings;
                }

                var printedPages = selectedPages.Select(page => new EdpPrintPage
                {
                    GroupName = page.GroupName,
                    IsGroupCover = page.IsGroupCover,
                    Labels = page.Labels.Select(label => label.CopyForPrintHistory()).ToList()
                }).ToList();

                _isPrinting = true;
                SetLoadingProgress(true, "?ang in v? l?u l?ch s? EDP...");
                var printStartedAt = DateTime.Now;
                var printed = await Task.Run(() => PrintPages(printedPages, printerSettings));
                if (printed)
                {
                    try
                    {
                        await Task.Run(() => SavePrintHistory(printedPages, printStartedAt));
                    }
                    catch (Exception ex)
                    {
                        MessageBox.Show(this, "Kh?ng th? l?u Excel l?ch s? in EDP: " + ex.Message);
                    }
                }
            }
            catch (Exception ex)
            {
                MessageBox.Show(this, "Kh?ng th? t?i ho?c in EDP: " + ex.Message);
            }
            finally
            {
                if (_isPrinting)
                {
                    _isPrinting = false;
                    SetLoadingProgress(false, string.Empty);
                }
            }
        }

        private bool PrintPages(List<EdpPrintPage> pages, PrinterSettings printerSettings)
        {
            if (pages.Any(page => !page.IsGroupCover))
            {
                var layoutError = GetLayoutFitError();
                if (layoutError != null)
                    throw new InvalidDataException(layoutError);
            }

            using (var document = new PrintDocument())
            {
                document.PrinterSettings = printerSettings;
                document.DocumentName = "EDP";
                document.PrintController = new StandardPrintController();
                document.DefaultPageSettings.PaperSize = new PaperSize(
                    _template.PaperSize ?? "Custom",
                    MillimetersToHundredthsOfAnInch(GetPaperWidthMillimeters()),
                    MillimetersToHundredthsOfAnInch(GetPaperHeightMillimeters()));
                document.DefaultPageSettings.Landscape = false;
                document.DefaultPageSettings.Margins = new Margins(0, 0, 0, 0);

                var pageIndex = 0;
                var canceled = false;
                document.PrintPage += (s, args) =>
                {
                    args.Graphics.PageUnit = GraphicsUnit.Millimeter;
                    DrawPage(args.Graphics, pages[pageIndex], useBarcodeCache: false);
                    pageIndex++;
                    args.HasMorePages = pageIndex < pages.Count;
                };
                document.EndPrint += (s, args) => canceled = args.Cancel;
                document.Print();
                return !canceled && pageIndex == pages.Count;
            }
        }

        private static void SavePrintHistory(List<EdpPrintPage> pages, DateTime printStartedAt)
        {
            var directory = Path.Combine(Conditional.ConfigurationDirectory, "LichSuInEDP",
                printStartedAt.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture));
            Directory.CreateDirectory(directory);

            var time = printStartedAt.ToString("HH-mm-ss-fff", CultureInfo.InvariantCulture);
            var temporaryPath = Path.Combine(directory, Guid.NewGuid().ToString("N") + ".tmp.xlsx");
            try
            {
                SaveConditionResults(pages, temporaryPath);
                for (var attempt = 0; ; attempt++)
                {
                    var fileName = attempt == 0 ? time : time + "_" + attempt.ToString(CultureInfo.InvariantCulture);
                    var filePath = Path.Combine(directory, fileName + ".xlsx");
                    try
                    {
                        File.Move(temporaryPath, filePath);
                        break;
                    }
                    catch (IOException) when (File.Exists(filePath))
                    {
                        // Another job already used this timestamp.
                    }
                }
            }
            finally
            {
                if (File.Exists(temporaryPath))
                    File.Delete(temporaryPath);
            }
        }

        private void PreviewPanel_Paint(object sender, PaintEventArgs e)
        {
            if (_template == null)
                return;

            var pageWidthMm = GetPaperWidthMillimeters();
            var pageHeightMm = GetPaperHeightMillimeters();
            var scale = (plPriviewPageLotNo.ClientSize.Width - 16f) / pageWidthMm;
            if (scale <= 0)
                return;

            const float pageGapPixels = 16f;
            const float pageMarginPixels = 8f;
            var layoutError = GetLayoutFitError();
            var pageCount = Math.Max(1, _printPages.Count);
            var pageWidthPixels = pageWidthMm * scale;
            var pageHeightPixels = pageHeightMm * scale;
            var left = (plPriviewPageLotNo.ClientSize.Width - pageWidthPixels) / 2f;
            var scrollPosition = plPriviewPageLotNo.AutoScrollPosition;
            var pageStridePixels = pageHeightPixels + pageGapPixels;
            var viewportTop = -scrollPosition.Y;
            var viewportBottom = viewportTop + plPriviewPageLotNo.ClientSize.Height;
            e.Graphics.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;

            var firstPage = Math.Max(0, (int)Math.Floor(
                (viewportTop - pageMarginPixels - pageHeightPixels) / pageStridePixels) + 1);
            var lastPage = Math.Min(pageCount - 1, (int)Math.Ceiling(
                (viewportBottom - pageMarginPixels) / pageStridePixels) - 1);
            for (var pageIndex = firstPage; pageIndex <= lastPage; pageIndex++)
            {
                var pageTop = pageMarginPixels + scrollPosition.Y + pageIndex * pageStridePixels;
                if (pageTop >= plPriviewPageLotNo.ClientSize.Height || pageTop + pageHeightPixels <= 0)
                    continue;

                var state = e.Graphics.Save();
                using (var transform = new System.Drawing.Drawing2D.Matrix(
                    scale,
                    0,
                    0,
                    scale,
                    left + scrollPosition.X,
                    pageMarginPixels + scrollPosition.Y + pageIndex * (pageHeightPixels + pageGapPixels)))
                {
                    e.Graphics.Transform = transform;
                }

                var page = pageIndex < _printPages.Count ? _printPages[pageIndex] : null;
                DrawPage(e.Graphics, page, useBarcodeCache: true);
                e.Graphics.Restore(state);
                if (page != null && !page.IsGroupCover && layoutError != null)
                {
                    var warningBounds = new RectangleF(
                        left + scrollPosition.X + 8,
                        pageTop + 4,
                        Math.Max(1, pageWidthPixels - 16),
                        20);
                    using (var warningFont = new Font("Arial", 9f, FontStyle.Bold))
                    using (var warningBrush = new SolidBrush(Color.DarkRed))
                    using (var backgroundBrush = new SolidBrush(Color.FromArgb(230, Color.White)))
                    {
                        e.Graphics.FillRectangle(backgroundBrush, warningBounds);
                        e.Graphics.DrawString(
                            "Mẫu vượt khổ giấy - hãy chỉnh trong Form1.",
                            warningFont,
                            warningBrush,
                            warningBounds);
                    }
                }
            }
        }

        private void PreviewPanel_Resize(object sender, EventArgs e)
        {
            UpdatePreviewScrollSize();
            plPriviewPageLotNo.Invalidate();
        }

        private void UpdatePreviewScrollSize()
        {
            var scale = (plPriviewPageLotNo.ClientSize.Width - 16f) / GetPaperWidthMillimeters();
            if (scale <= 0)
                return;

            var pageHeightMm = GetPaperHeightMillimeters();
            const float pageGapPixels = 16f;
            const float pageMarginPixels = 8f;
            var pageCount = Math.Max(1, _printPages.Count);
            var contentHeight = 2 * pageMarginPixels +
                pageCount * pageHeightMm * scale +
                (pageCount - 1) * pageGapPixels;
            plPriviewPageLotNo.AutoScrollMinSize = new Size(
                0,
                (int)Math.Ceiling(contentHeight));
        }

        private void DrawPage(Graphics graphics, EdpPrintPage page, bool useBarcodeCache)
        {
            var pageWidthMm = GetPaperWidthMillimeters();
            var pageHeightMm = GetPaperHeightMillimeters();
            var state = graphics.Save();
            try
            {
                graphics.SetClip(
                    new RectangleF(0, 0, pageWidthMm, pageHeightMm),
                    System.Drawing.Drawing2D.CombineMode.Intersect);
                using (var pageBrush = new SolidBrush(Color.White))
                    graphics.FillRectangle(pageBrush, 0, 0, pageWidthMm, pageHeightMm);

                if (page == null)
                    return;
                if (page.IsGroupCover)
                {
                    DrawGroupCoverTitle(graphics, page.GroupName, pageWidthMm, pageHeightMm);
                    return;
                }

                const float gapMm = 5.5f;
                var labelHeightMm = PixelsToMillimeters(GetLabelHeightPixels());

                var count = page.Labels.Count;
                for (var index = 0; index < count; index++)
                {
                    var y = index * (labelHeightMm + gapMm);
                    DrawLabel(graphics, 0f, y, page.Labels[index], useBarcodeCache);
                }
            }
            finally
            {
                graphics.Restore(state);
            }
        }

        private string GetLayoutFitError()
        {
            const int labelsPerPage = 5;
            const float gapMm = 5.5f;
            var pageWidthMm = GetPaperWidthMillimeters();
            var pageHeightMm = GetPaperHeightMillimeters();
            var labelWidthMm = PixelsToMillimeters(GetLabelWidthPixels());
            var labelHeightMm = PixelsToMillimeters(GetLabelHeightPixels());
            var totalHeightMm = labelsPerPage * labelHeightMm + (labelsPerPage - 1) * gapMm;
            if (labelWidthMm > pageWidthMm || totalHeightMm > pageHeightMm)
                return string.Format(
                    CultureInfo.CurrentCulture,
                    "Mẫu EDP rộng {0:0.##} mm, 5 nhãn cao {1:0.##} mm; vượt khổ giấy {2:0.##} x {3:0.##} mm.",
                    labelWidthMm,
                    totalHeightMm,
                    pageWidthMm,
                    pageHeightMm);

            return null;
        }

        private static void DrawGroupCoverTitle(
            Graphics graphics, string title, float pageWidthMm, float pageHeightMm)
        {
            var horizontalMarginMm = Math.Min(10f, pageWidthMm * 0.05f);
            var titleWidthMm = pageWidthMm - horizontalMarginMm * 2f;
            var titleHeightMm = Math.Min(10f, pageHeightMm / 4f);
            var topMarginMm = Math.Min(8f, pageHeightMm * 0.03f);
            var bottomMarginMm = Math.Min(8f, pageHeightMm * 0.03f);
            var titleText = title ?? string.Empty;
            var fontSize = 12f;

            using (var format = new StringFormat(StringFormat.GenericTypographic)
            {
                Alignment = StringAlignment.Center,
                LineAlignment = StringAlignment.Center,
                Trimming = StringTrimming.EllipsisCharacter,
                FormatFlags = StringFormatFlags.NoWrap
            })
            using (var brush = new SolidBrush(Color.Black))
            {
                Font font;
                while (true)
                {
                    font = new Font("Arial", fontSize, FontStyle.Bold, GraphicsUnit.World);
                    if (graphics.MeasureString(titleText, font, int.MaxValue, format).Width <= titleWidthMm ||
                        fontSize <= 2f)
                        break;

                    font.Dispose();
                    fontSize -= 0.25f;
                }

                using (font)
                {
                    var topBounds = new RectangleF(
                        horizontalMarginMm, topMarginMm, titleWidthMm, titleHeightMm);
                    var bottomBounds = new RectangleF(
                        horizontalMarginMm, pageHeightMm - bottomMarginMm - titleHeightMm,
                        titleWidthMm, titleHeightMm);
                    graphics.DrawString(titleText, font, brush, topBounds, format);

                    var state = graphics.Save();
                    graphics.TranslateTransform(
                        bottomBounds.Left + bottomBounds.Width / 2f,
                        bottomBounds.Top + bottomBounds.Height / 2f);
                    graphics.RotateTransform(180f);
                    graphics.DrawString(titleText, font, brush,
                        new RectangleF(-bottomBounds.Width / 2f, -bottomBounds.Height / 2f,
                            bottomBounds.Width, bottomBounds.Height),
                        format);
                    graphics.Restore(state);
                }
            }
        }

        private void DrawLabel(Graphics graphics, float x, float y, EdpLabel label, bool useBarcodeCache)
        {
            var state = graphics.Save();
            graphics.TranslateTransform(x, y);
            foreach (var item in _template.Items)
                DrawLayoutItem(graphics, item, label, useBarcodeCache);

            // Redraw the grid above shaded cells so the cell borders remain crisp.
            foreach (var line in _template.Lines ?? new List<Form1.LineObject>())
            {
                using (var linePen = new Pen(Color.Black, Math.Max(0.15f, PixelsToMillimeters(line.Thickness))))
                {
                    graphics.DrawLine(
                        linePen,
                        PixelsToMillimeters(line.Start.X),
                        PixelsToMillimeters(line.Start.Y),
                        PixelsToMillimeters(line.End.X),
                        PixelsToMillimeters(line.End.Y));
                }
            }
            graphics.Restore(state);
        }

        private void DrawLayoutItem(Graphics graphics, Form1.LayoutItem item, EdpLabel label, bool useBarcodeCache)
        {
            if (item == null)
                return;

            var x = PixelsToMillimeters(item.X);
            var y = PixelsToMillimeters(item.Y);
            var width = PixelsToMillimeters(item.Width);
            var height = PixelsToMillimeters(item.Height);
            var placeholderKey = item.ReplaceText == true ? GetPlaceholderKey(item.Text) : null;
            var text = placeholderKey != null ? label.Get(placeholderKey) : item.Text;
            if (placeholderKey != null &&
                (string.Equals(placeholderKey, "TASCDA", StringComparison.OrdinalIgnoreCase) ||
                 string.Equals(placeholderKey, "TASCDB", StringComparison.OrdinalIgnoreCase) ||
                 string.Equals(placeholderKey, "GUMCDA", StringComparison.OrdinalIgnoreCase) ||
                 string.Equals(placeholderKey, "GUMCDB", StringComparison.OrdinalIgnoreCase)))
            {
                var partName = label.Get(placeholderKey + "Name");
                if (!string.IsNullOrWhiteSpace(partName))
                    text = partName;
            }
            if (string.Equals(item.Type, "Label", StringComparison.OrdinalIgnoreCase))
            {
                if (!string.IsNullOrWhiteSpace(item.BackgroundColor) && width > 0 && height > 0)
                {
                    using (var backgroundBrush = new SolidBrush(ColorTranslator.FromHtml(item.BackgroundColor)))
                        graphics.FillRectangle(backgroundBrush, x, y, width, height);
                }

                if (string.IsNullOrEmpty(text))
                    return;

                var style = FontStyle.Regular;
                if (item.Bold == true)
                    style |= FontStyle.Bold;
                if (item.Italic == true)
                    style |= FontStyle.Italic;

                var fontSizePoints = Math.Max(4f, item.FontSize ?? 8.25f);
                var fontSizeMillimeters = fontSizePoints * 25.4f / 72f;
                using (var font = new Font("MS Gothic", fontSizeMillimeters, style, GraphicsUnit.World))
                using (var brush = new SolidBrush(Color.Black))
                {
                    if (item.VerticalText == true)
                    {
                        var textToDraw = text.Replace("\r", string.Empty).Replace("\n", string.Empty);
                        var lineHeight = font.GetHeight(graphics);
                        var currentY = y + Math.Max(0f, (height - lineHeight * textToDraw.Length) / 2f);
                        foreach (var character in textToDraw)
                        {
                            if (currentY >= y + height)
                                break;
                            var characterText = character.ToString();
                            var characterWidth = graphics.MeasureString(characterText, font).Width;
                            var characterX = x + Math.Max(0f, (width - characterWidth) / 2f);
                            graphics.DrawString(characterText, font, brush,
                                new RectangleF(characterX, currentY, width - (characterX - x), y + height - currentY));
                            currentY += lineHeight;
                        }
                    }
                    else
                    {
                        var isFullTextNote =
                            string.Equals(placeholderKey, "ProcessingA", StringComparison.OrdinalIgnoreCase) ||
                            string.Equals(placeholderKey, "ProcessingB", StringComparison.OrdinalIgnoreCase) ||
                            string.Equals(placeholderKey, "BIKO", StringComparison.OrdinalIgnoreCase);
                        using (var format = new StringFormat(StringFormat.GenericTypographic)
                        {
                            Trimming = isFullTextNote ? StringTrimming.None : StringTrimming.EllipsisCharacter,
                            FormatFlags = isFullTextNote
                                ? (StringFormatFlags)0
                                : StringFormatFlags.NoWrap
                        })
                        {
                            if (item.Text == "{OrderQuantity}")
                            {
                                format.Alignment = StringAlignment.Far;
                                format.LineAlignment = StringAlignment.Center;
                            }
                            else if (string.Equals(placeholderKey, "ShelfWire", StringComparison.OrdinalIgnoreCase))
                            {
                                format.Alignment = StringAlignment.Center;
                                format.LineAlignment = StringAlignment.Center;
                            }
                            else if (string.Equals(placeholderKey, "JUN", StringComparison.OrdinalIgnoreCase))
                            {
                                format.Alignment = StringAlignment.Far;
                                format.LineAlignment = StringAlignment.Center;
                            }

                            var bounds = new RectangleF(x, y, width, height);
                            if (isFullTextNote)
                            {
                                const float minimumFontSize = 3f * 25.4f / 72f;
                                Font fittedFont = null;
                                try
                                {
                                    var layoutSize = new SizeF(width, 100000f);
                                    var textSize = graphics.MeasureString(text, font, layoutSize, format);
                                    if (textSize.Height > height)
                                    {
                                        using (var minimumFont = new Font(
                                            font.FontFamily, minimumFontSize, style, font.Unit))
                                        {
                                            if (graphics.MeasureString(text, minimumFont, layoutSize, format).Height > height)
                                                throw new InvalidDataException(
                                                    "Ghi chú đầu A/B vượt quá kích thước ô, không thể hiển thị đầy đủ.");
                                        }

                                        var minimumSize = minimumFontSize;
                                        var maximumSize = font.Size;
                                        for (var iteration = 0; iteration < 16; iteration++)
                                        {
                                            var candidateSize = (minimumSize + maximumSize) / 2f;
                                            using (var candidateFont = new Font(
                                                font.FontFamily, candidateSize, style, font.Unit))
                                            {
                                                var candidateHeight = graphics.MeasureString(
                                                    text, candidateFont, layoutSize, format).Height;
                                                if (candidateHeight <= height)
                                                    minimumSize = candidateSize;
                                                else
                                                    maximumSize = candidateSize;
                                            }
                                        }

                                        fittedFont = new Font(font.FontFamily, minimumSize, style, font.Unit);
                                    }

                                    graphics.DrawString(text, fittedFont ?? font, brush, bounds, format);
                                }
                                finally
                                {
                                    if (fittedFont != null)
                                        fittedFont.Dispose();
                                }
                                return;
                            }

                            var isJapaneseCaption = placeholderKey == null && text.Any(character =>
                                (character >= '\u3040' && character <= '\u30ff') ||
                                (character >= '\u3400' && character <= '\u9fff') ||
                                (character >= '\uff66' && character <= '\uff9f'));
                            var isKawamukiValue =
                                string.Equals(placeholderKey, "KAWAA", StringComparison.OrdinalIgnoreCase) ||
                                string.Equals(placeholderKey, "KAWAB", StringComparison.OrdinalIgnoreCase);
                            var isTerminalValue =
                                string.Equals(placeholderKey, "TASCDA", StringComparison.OrdinalIgnoreCase) ||
                                string.Equals(placeholderKey, "TASCDB", StringComparison.OrdinalIgnoreCase);
                            var isEdpSymbol = string.Equals(
                                placeholderKey, "EdpSymbol", StringComparison.OrdinalIgnoreCase);
                            var isWutiValue =
                                string.Equals(placeholderKey, "WUTIA", StringComparison.OrdinalIgnoreCase) ||
                                string.Equals(placeholderKey, "WUTIB", StringComparison.OrdinalIgnoreCase);
                            if (isJapaneseCaption || item.ReplaceText != true || isKawamukiValue ||
                                isWutiValue)
                            {
                                format.Alignment = StringAlignment.Center;
                                format.LineAlignment = StringAlignment.Center;
                            }
                            if (isJapaneseCaption || isEdpSymbol || isKawamukiValue ||
                                isWutiValue || isTerminalValue ||
                                string.Equals(placeholderKey, "SENSYU", StringComparison.OrdinalIgnoreCase) ||
                                string.Equals(placeholderKey, "GUMCDA", StringComparison.OrdinalIgnoreCase) ||
                                string.Equals(placeholderKey, "GUMCDB", StringComparison.OrdinalIgnoreCase))
                            {
                                if (width <= 0 || height <= 0)
                                    return;

                                var textSize = graphics.MeasureString(text, font, int.MaxValue, format);
                                var scale = width / textSize.Width;
                                if (isJapaneseCaption || isEdpSymbol || isKawamukiValue ||
                                    isWutiValue || isTerminalValue)
                                    scale = Math.Min(scale, height / textSize.Height);
                                if (string.Equals(placeholderKey, "SENSYU", StringComparison.OrdinalIgnoreCase))
                                {
                                    const float minimumSensyuFontSizePoints = 19f;
                                    var minimumFontSizeMillimeters =
                                        minimumSensyuFontSizePoints * 25.4f / 72f;
                                    scale = Math.Max(scale, minimumFontSizeMillimeters / font.Size);
                                }

                                if (scale < 1f)
                                {
                                    using (var fittedFont = new Font(font.FontFamily, font.Size * scale, style, font.Unit))
                                        graphics.DrawString(text, fittedFont, brush, bounds, format);
                                    return;
                                }
                            }

                            graphics.DrawString(text, font, brush, bounds, format);
                        }
                    }
                }
                return;
            }

            if (string.Equals(item.Type, "Barcode", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(item.Type, "QRCode", StringComparison.OrdinalIgnoreCase))
            {
                if (string.IsNullOrWhiteSpace(text) || width <= 0 || height <= 0)
                    return;

                var format = string.Equals(item.Type, "QRCode", StringComparison.OrdinalIgnoreCase)
                    ? BarcodeFormat.QR_CODE
                    : BarcodeFormat.CODE_128;
                if (useBarcodeCache)
                {
                    var image = GetBarcodeImage(text, format, item.Width, item.Height);
                    graphics.DrawImage(image, x, y, width, height);
                }
                else
                {
                    using (var image = CreateBarcodeImage(text, format, item.Width, item.Height))
                        graphics.DrawImage(image, x, y, width, height);
                }

                return;
            }

            if (string.Equals(item.Type, "Image", StringComparison.OrdinalIgnoreCase) &&
                !string.IsNullOrWhiteSpace(item.ImagePath) && File.Exists(item.ImagePath) && width > 0 && height > 0)
            {
                using (var image = Image.FromFile(item.ImagePath))
                    graphics.DrawImage(image, x, y, width, height);
            }
        }

        private float PixelsToMillimeters(float pixels)
        {
            var dpi = _template.Dpi.GetValueOrDefault(96f);
            return pixels * 25.4f / (dpi > 0 ? dpi : 96f);
        }

        private float GetPaperWidthMillimeters()
        {
            return _template.PaperWidth.Value;
        }

        private float GetPaperHeightMillimeters()
        {
            return _template.PaperHeight.Value;
        }

        private static int MillimetersToHundredthsOfAnInch(float millimeters)
        {
            return Math.Max(1, (int)Math.Round(millimeters / 25.4f * 100f));
        }

        private int GetLabelWidthPixels()
        {
            var width = (_template.Lines ?? new List<Form1.LineObject>())
                .Select(line => Math.Max(line.Start.X, line.End.X))
                .DefaultIfEmpty(0)
                .Max();
            return Math.Max(width, (_template.Items ?? new List<Form1.LayoutItem>())
                .Select(item => item.X + item.Width)
                .DefaultIfEmpty(0)
                .Max());
        }

        private int GetLabelHeightPixels()
        {
            var height = (_template.Lines ?? new List<Form1.LineObject>())
                .Select(line => Math.Max(line.Start.Y, line.End.Y) + 1)
                .DefaultIfEmpty(0)
                .Max();
            return Math.Max(height, (_template.Items ?? new List<Form1.LayoutItem>())
                .Select(item => item.Y + item.Height)
                .DefaultIfEmpty(0)
                .Max());
        }

        private static string GetPlaceholderKey(string text)
        {
            return (text ?? string.Empty).Trim().Trim('{', '}').Trim();
        }

        private static Bitmap CreateBarcodeImage(string value, BarcodeFormat format, int width, int height)
        {
            var writer = new BarcodeWriter<Bitmap>
            {
                Format = format,
                Options = new EncodingOptions
                {
                    Width = Math.Max(1, width),
                    Height = Math.Max(1, height),
                    Margin = format == BarcodeFormat.QR_CODE ? 0 : 2,
                    PureBarcode = true
                },
                Renderer = new BitmapBarcodeRenderer()
            };
            return writer.Write(value);
        }

        private Bitmap GetBarcodeImage(string value, BarcodeFormat format, int width, int height)
        {
            var key = format + "|" + width + "|" + height + "|" + value;
            Bitmap image;
            if (_barcodeImages.TryGetValue(key, out image))
                return image;

            image = CreateBarcodeImage(value, format, width, height);
            _barcodeImages.Add(key, image);
            _barcodeImageOrder.Enqueue(key);

            if (_barcodeImageOrder.Count > BarcodeImageCacheCapacity)
            {
                var oldestKey = _barcodeImageOrder.Dequeue();
                Bitmap oldestImage;
                if (_barcodeImages.TryGetValue(oldestKey, out oldestImage))
                {
                    _barcodeImages.Remove(oldestKey);
                    oldestImage.Dispose();
                }
            }

            return image;
        }

        private void btnOpenCondition_Click(object sender, EventArgs e)
        {
            bool splitIntoTwoGroups;
            using (var form = new Conditional())
            {
                form.ShowDialog(this);
                splitIntoTwoGroups = form.SplitIntoTwoGroups;
            }
            try
            {
                RebuildPrintPages(splitIntoTwoGroups);
            }
            catch (Exception ex)
            {
                UpdatePreviewScrollSize();
                plPriviewPageLotNo.Invalidate();
                MessageBox.Show("Không thể áp dụng nhóm điều kiện: " + ex.Message);
            }
        }

        private sealed class EdpPrintPage
        {
            public string GroupName { get; set; }
            public string PrintGroupName { get; set; }
            public bool IsGroupCover { get; set; }
            public List<EdpLabel> Labels { get; set; } = new List<EdpLabel>();
        }

        private sealed class PrintGroupOption
        {
            public string Name { get; set; }
            public int LabelCount { get; set; }

            public override string ToString()
            {
                return Name + " (" + LabelCount + " EDP)";
            }
        }

        private sealed class EdpRequest
        {
            public string Sequence { get; set; }
            public string EdpSymbol { get; set; }
            public decimal? Quantity { get; set; }
            public string SoDay { get; set; }
        }

        private sealed class EdpLabel
        {
            private readonly Dictionary<string, string> _values;
            public string MatchedCondition { get; set; }
            public bool IsAutomatic { get; set; }

            public EdpLabel(Dictionary<string, string> values)
            {
                _values = values;
            }

            public EdpLabel CopyForPrintHistory()
            {
                return new EdpLabel(_values) { MatchedCondition = MatchedCondition, IsAutomatic = IsAutomatic };
            }

            public bool TryGetOrderQuantity(out decimal quantity)
            {
                return decimal.TryParse(Get("OrderQuantity"),
                    NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint,
                    CultureInfo.InvariantCulture, out quantity);
            }

            public bool TryGetActualQuantity(out decimal quantity)
            {
                return decimal.TryParse(Get("ActualQuantity"),
                    NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint,
                    CultureInfo.InvariantCulture, out quantity);
            }

            public EdpLabel CopyWithOrderQuantity(decimal quantity)
            {
                var quantityText = quantity.ToString("0.################", CultureInfo.InvariantCulture);
                var qrFields = Get("QrContent").Split(',');
                qrFields[3] = quantityText;
                var values = new Dictionary<string, string>(_values, _values.Comparer)
                {
                    ["OrderQuantity"] = quantityText,
                    ["SplitOrderQuantity"] = quantity.ToString("0.################", CultureInfo.InvariantCulture),
                    ["ActualQuantity"] = Get("ActualQuantity"),
                    ["QrContent"] = string.Join(",", qrFields)
                };
                return new EdpLabel(values) { MatchedCondition = MatchedCondition, IsAutomatic = IsAutomatic };
            }

            public string Get(string key)
            {
                string value;
                return _values.TryGetValue(key ?? string.Empty, out value) ? value : string.Empty;
            }
        }

        private sealed class BitmapBarcodeRenderer : IBarcodeRenderer<Bitmap>
        {
            public Bitmap Render(BitMatrix matrix, BarcodeFormat format, string content)
            {
                return RenderMatrix(matrix, format);
            }

            public Bitmap Render(BitMatrix matrix, BarcodeFormat format, string content, EncodingOptions options)
            {
                return RenderMatrix(matrix, format);
            }

            private static Bitmap RenderMatrix(BitMatrix matrix, BarcodeFormat format)
            {
                var left = 0;
                var top = 0;
                var right = matrix.Width - 1;
                var bottom = matrix.Height - 1;
                if (format == BarcodeFormat.QR_CODE)
                {
                    var minX = matrix.Width;
                    var minY = matrix.Height;
                    var maxX = -1;
                    var maxY = -1;
                    for (var y = 0; y < matrix.Height; y++)
                    {
                        for (var x = 0; x < matrix.Width; x++)
                        {
                            if (!matrix[x, y])
                                continue;

                            minX = Math.Min(minX, x);
                            minY = Math.Min(minY, y);
                            maxX = Math.Max(maxX, x);
                            maxY = Math.Max(maxY, y);
                        }
                    }

                    if (maxX >= minX && maxY >= minY)
                    {
                        left = minX;
                        top = minY;
                        right = maxX;
                        bottom = maxY;
                    }
                }

                var contentWidth = right - left + 1;
                var contentHeight = bottom - top + 1;
                var bitmap = new Bitmap(matrix.Width, matrix.Height, PixelFormat.Format32bppArgb);
                var width = matrix.Width;
                var height = matrix.Height;
                var bounds = new Rectangle(0, 0, width, height);
                var data = bitmap.LockBits(bounds, ImageLockMode.WriteOnly, PixelFormat.Format32bppArgb);
                try
                {
                    var row = new int[width];
                    for (var y = 0; y < height; y++)
                    {
                        var sourceY = top + (int)((long)y * contentHeight / height);
                        for (var x = 0; x < width; x++)
                        {
                            var sourceX = left + (int)((long)x * contentWidth / width);
                            row[x] = matrix[sourceX, sourceY]
                                ? unchecked((int)0xFF000000)
                                : unchecked((int)0xFFFFFFFF);
                        }
                        Marshal.Copy(row, 0, IntPtr.Add(data.Scan0, y * data.Stride), row.Length);
                    }
                }
                finally
                {
                    bitmap.UnlockBits(data);
                }

                return bitmap;
            }
        }

        private void button1_Click(object sender, EventArgs e)
        {
            using (var form = new Form1())
            {
                form.ShowDialog(this);
            }
        }
    }
}
