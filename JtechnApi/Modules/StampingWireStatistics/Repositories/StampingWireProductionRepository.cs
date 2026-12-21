using System.Data;
using JtechnApi.Shares.Connects;

namespace JtechnApi.Modules.StampingWireStatistics.Repositories
{
    public class StampingWireProductionRepository
    {
        private const int MaxRows = 5000;
        private const string TargetTable = "dbo.Control_StampingWire_Visualize_Status";
        private readonly AdoJtecDB_KhoaB _database;
        private readonly AdoJtecDB_Capu _capuDatabase;

        public StampingWireProductionRepository(AdoJtecDB_KhoaB database, AdoJtecDB_Capu capuDatabase)
        {
            _database = database;
            _capuDatabase = capuDatabase;
        }

        public (decimal Target, decimal Actual) GetStampingProductionForToday()
        {
            const string sql = @"
DECLARE @TuNgay DATE = CONVERT(DATE, GETDATE());
DECLARE @DenNgay DATE = @TuNgay;

WITH Src AS (
    SELECT
        [Machine],
        [tennguoilam],
        [Trangthai],
        [macd],
        [soluongyc],
        [soluongthucte],
        CONVERT(DATE, [ngaylam]) AS [DateIn],
        DATEPART(HOUR, [ngaylam]) AS [HourIn]
    FROM [STOCKMANAGEMENT].[dbo].[Ghichithinoi2020]
    WHERE CONVERT(DATE, [ngaylam]) >= @TuNgay
      AND CONVERT(DATE, [ngaylam]) <= @DenNgay
),
Hourly AS (
    SELECT [Machine], [tennguoilam], [DateIn], [HourIn],
           SUM([soluongthucte]) AS [Total]
    FROM Src
    GROUP BY [Machine], [tennguoilam], [DateIn], [HourIn]
),
PerMachine AS (
    SELECT [Machine], [tennguoilam], [DateIn] AS [DateWork],
           SUM([Total]) AS [Total],
           COUNT([HourIn]) AS [HourWork]
    FROM Hourly
    GROUP BY [Machine], [tennguoilam], [DateIn]
),
tb3 AS (
    SELECT [DateWork] AS [Ngày],
           ROUND(SUM([HourWork]) * 74.5, 2) AS [Mục tiêu],
           SUM([Total]) AS [Sản lượng],
           SUM([HourWork]) AS [Thời gian],
           COUNT(DISTINCT [Machine]) AS [Số máy]
    FROM PerMachine
    GROUP BY [DateWork]
),
Dist AS (
    SELECT DISTINCT [Trangthai], [macd], [soluongyc], [DateIn] AS [ngaylam]
    FROM Src
),
Bo AS (
    SELECT [TENBO], [MaCD], COUNT([STT]) AS [TT]
    FROM [STOCKMANAGEMENT].[dbo].[TESTDATANOI2020]
    GROUP BY [TENBO], [MaCD]
),
tb4 AS (
    SELECT d.[ngaylam],
           SUM(d.[soluongyc] * b.[TT]) AS [dây cắt]
    FROM Dist d
    LEFT JOIN Bo b
           ON d.[macd] = b.[MaCD]
          AND d.[Trangthai] = b.[TENBO]
    GROUP BY d.[ngaylam]
)
SELECT tb3.[Mục tiêu], tb3.[Sản lượng]
FROM tb3
INNER JOIN tb4 ON tb3.[Ngày] = tb4.[ngaylam];";

            var result = _capuDatabase.LoadTable(sql);
            if (result.Rows.Count == 0)
            {
                throw new InvalidOperationException("Không có dữ liệu mục tiêu và sản lượng trong JtecDB_Capu cho ngày hiện tại.");
            }

            return (
                Convert.ToDecimal(result.Rows[0]["Mục tiêu"]),
                Convert.ToDecimal(result.Rows[0]["Sản lượng"]));
        }

        public object GetSnapshot()
        {
            var countSql = $"SELECT COUNT_BIG(1) AS TotalRows FROM {TargetTable}";
            Console.WriteLine($"[StampingWireProduction SQL] {countSql}");
            var countTable = _database.LoadTable(countSql);
            var dataSql = $"SELECT TOP ({MaxRows}) * FROM {TargetTable} ORDER BY DateProduction DESC, MinuteProduction DESC";
            Console.WriteLine($"[StampingWireProduction SQL] {dataSql}");
            var dataTable = _database.LoadTable(dataSql);
            var midDayTargetSql = $"SELECT * FROM {TargetTable} WHERE (TRY_CONVERT(time(7), MinuteProduction) >= CONVERT(time(7), '13:30:00') AND TRY_CONVERT(time(7), MinuteProduction) < CONVERT(time(7), '13:31:00') OR CONVERT(varchar(50), MinuteProduction) LIKE '%13:30%')";
            Console.WriteLine($"[StampingWireProduction SQL] {midDayTargetSql}");
            var midDayTargetRows = _database.LoadTable(midDayTargetSql);
            var targetSql = $"SELECT * FROM {TargetTable} WHERE (TRY_CONVERT(time(7), MinuteProduction) >= CONVERT(time(7), '21:30:00') AND TRY_CONVERT(time(7), MinuteProduction) < CONVERT(time(7), '21:31:00') OR CONVERT(varchar(50), MinuteProduction) LIKE '%21:30%')";
            Console.WriteLine($"[StampingWireProduction SQL] {targetSql}");
            var targetRows = _database.LoadTable(targetSql);
            var totalRows = Convert.ToInt64(countTable.Rows[0]["TotalRows"]);
            var midDayTargetRowValues = ToRows(midDayTargetRows);
            var targetRowValues = ToRows(targetRows);
            Console.WriteLine($"[StampingWireProduction SQL] Kết quả: {totalRows} dòng tổng cộng, {dataTable.Rows.Count} dòng truy vấn chính, {midDayTargetRowValues.Count} dòng target 13:30, {targetRowValues.Count} dòng target 21:30.");
            var rows = ToRows(dataTable)
                .Concat(targetRowValues.Where(targetRow =>
                    !dataTable.AsEnumerable().Any(dataRow =>
                        dataTable.Columns.Cast<DataColumn>().All(column =>
                            Equals(
                                targetRow[column.ColumnName],
                                dataRow.IsNull(column) ? null : dataRow[column])))))
                .ToList();

            return new
            {
                TotalRows = totalRows,
                IsTruncated = totalRows > MaxRows,
                Columns = dataTable.Columns.Cast<DataColumn>()
                    .Select(column => column.ColumnName)
                    .ToArray(),
                MidDayTargetRows = midDayTargetRowValues,
                EndOfDayTargetRows = targetRowValues,
                Rows = rows
            };
        }

        private static List<Dictionary<string, object>> ToRows(DataTable table)
        {
            return table.AsEnumerable()
                .Select(row => table.Columns.Cast<DataColumn>()
                    .ToDictionary(
                        column => column.ColumnName,
                        column => row.IsNull(column) ? null : row[column],
                        StringComparer.OrdinalIgnoreCase))
                .ToList();
        }
    }
}
