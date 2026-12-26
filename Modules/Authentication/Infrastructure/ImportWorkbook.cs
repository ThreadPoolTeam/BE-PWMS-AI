using System.Globalization;
using System.IO.Compression;
using Authentication.Application;
using Authentication.Application.Features.ImportUsers;
using BuildingBlocks.Exceptions;
using ClosedXML.Excel;
using DocumentFormat.OpenXml.Packaging;

namespace Authentication.Infrastructure;

internal sealed record SheetRow(int Number, ImportCandidate Candidate);
internal sealed record SheetContents(SheetRow[] Rows, List<ImportIssue> Issues);

internal sealed class ImportWorkbook(RequestValidator validator)
{
    public const string ContentType = "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet";
    private const int MaxBytesExpanded = 20 * 1024 * 1024;
    private static readonly string[] Headers = ["Mã nhân viên", "Họ tên", "Tên đăng nhập", "Email", "Số điện thoại", "Bộ phận", "Vai trò"];
    private static readonly string[] Fields = ["employeeCode", "fullName", "userName", "email", "phoneNumber", "department", "roles"];

    public async Task<SheetContents> Read(Stream file, string fileName, long length, CancellationToken ct)
    {
        if (!string.Equals(Path.GetExtension(fileName), ".xlsx", StringComparison.OrdinalIgnoreCase))
            throw new AppException(415, ApiCodes.UnsupportedMediaType, "Chỉ chấp nhận tệp .xlsx");
        if (length > MultipartFileRequest.MaxFileBytes)
            throw new AppException(413, ApiCodes.TooLarge, "Tệp nhập vượt quá 2 MB");

        using var buffer = new MemoryStream();
        await file.CopyToAsync(buffer, ct);
        buffer.Position = 0;
        try
        {
            await InspectPackage(buffer, ct);
            buffer.Position = 0;
            using (var package = SpreadsheetDocument.Open(buffer, isEditable: false))
            {
                if (package.DocumentType != DocumentFormat.OpenXml.SpreadsheetDocumentType.Workbook ||
                    package.WorkbookPart is null || package.WorkbookPart.VbaProjectPart is not null)
                    throw Invalid();
            }
            buffer.Position = 0;
            using var workbook = new XLWorkbook(buffer);
            var sheet = workbook.Worksheet(1);
            if (sheet.CellsUsed(XLCellsUsedOptions.Contents).Any(c => c.Address.ColumnNumber > Headers.Length && c.HasFormula) ||
                workbook.Worksheets.Skip(1).Any(s => s.CellsUsed(XLCellsUsedOptions.Contents).Any(c => c.HasFormula)))
                throw Invalid();
            var rows = ReadRows(sheet);
            foreach (var row in rows.Rows)
            {
                var failures = await validator.ValidateAsync(row.Candidate, ct);
                rows.Issues.AddRange(failures.Select(f => new ImportIssue(row.Number,
                    System.Text.Json.JsonNamingPolicy.CamelCase.ConvertName(f.PropertyName),
                    ApiCodes.ValidationFailed, f.ErrorMessage)));
            }
            return rows;
        }
        catch (Exception ex) when (ex is InvalidDataException or ArgumentException or InvalidOperationException or FormatException
            or System.Xml.XmlException or IOException or DocumentFormat.OpenXml.Packaging.OpenXmlPackageException)
        {
            throw Invalid();
        }
    }

    private static async Task InspectPackage(MemoryStream buffer, CancellationToken ct)
    {
        using var archive = new ZipArchive(buffer, ZipArchiveMode.Read, leaveOpen: true);
        if (archive.Entries.Count > 100 || archive.GetEntry("[Content_Types].xml") is null)
            throw Invalid();

        var bytes = new byte[8192];
        var total = 0;
        foreach (var entry in archive.Entries)
        {
            if (entry.FullName.Contains("vbaproject", StringComparison.OrdinalIgnoreCase) ||
                entry.FullName.StartsWith("xl/macrosheets/", StringComparison.OrdinalIgnoreCase))
                throw Invalid();
            await using var content = entry.Open();
            int read;
            while ((read = await content.ReadAsync(bytes, ct)) > 0)
            {
                total += read;
                if (total > MaxBytesExpanded) throw Invalid();
            }
        }
    }

    private static SheetContents ReadRows(IXLWorksheet sheet)
    {
        var rows = new List<SheetRow>();
        var issues = new List<ImportIssue>();
        if (Headers.Where((header, index) => Header(sheet.Cell(1, index + 1)) != header).Any())
            throw Invalid();

        foreach (var row in sheet.RowsUsed(XLCellsUsedOptions.Contents).Where(r => r.RowNumber() > 1))
        {
            var values = new string[Headers.Length];
            var hasFormula = false;
            for (var index = 0; index < values.Length; index++)
            {
                var cell = row.Cell(index + 1);
                if (cell.HasFormula)
                {
                    hasFormula = true;
                    issues.Add(new ImportIssue(row.RowNumber(), Fields[index], IdentityCodes.InvalidSpreadsheet,
                        "Ô nhập dữ liệu không được chứa công thức"));
                }

                values[index] = cell.HasFormula ? string.Empty : cell.GetFormattedString(CultureInfo.InvariantCulture).Trim();
            }

            if (!hasFormula && values.All(string.IsNullOrWhiteSpace)) continue;
            if (rows.Count == 500) throw Invalid();
            rows.Add(new SheetRow(row.RowNumber(), new ImportCandidate(values[0], values[1], values[2],
                values[3], values[4], values[5], values[6])));
        }

        if (rows.Count == 0) throw Invalid();
        return new SheetContents(rows.ToArray(), issues);
    }

    private static string? Header(IXLCell cell) => cell.HasFormula ? null : cell.GetString().Trim();

    public static byte[] Template(IEnumerable<(string Code, string Name)> roles)
    {
        using var book = new XLWorkbook();
        var sheet = book.AddWorksheet("Người dùng");
        for (var index = 0; index < Headers.Length; index++)
        {
            var column = sheet.Column(index + 1);
            column.Style.NumberFormat.Format = "@";
            column.Width = 24;
            sheet.Cell(1, index + 1).Value = Headers[index];
        }
        sheet.Row(1).Style.Font.Bold = true;

        var roleSheet = book.AddWorksheet("Vai trò");
        roleSheet.Cell(1, 1).Value = "Mã vai trò";
        roleSheet.Cell(1, 2).Value = "Tên vai trò";
        roleSheet.Cell(1, 3).Value = "Ngăn cách nhiều mã bằng dấu chấm phẩy.";
        var row = 2;
        foreach (var role in roles)
        {
            roleSheet.Cell(row, 1).Value = role.Code;
            roleSheet.Cell(row, 2).Value = role.Name;
            row++;
        }
        roleSheet.Columns(1, 3).AdjustToContents();
        using var stream = new MemoryStream();
        book.SaveAs(stream);
        return stream.ToArray();
    }

    private static AppException Invalid() =>
        new(422, IdentityCodes.InvalidSpreadsheet, "Tệp Excel không đúng mẫu, không có dữ liệu hoặc vượt quá giới hạn nhập");
}
