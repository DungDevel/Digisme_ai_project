using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using System.Xml;
using System.Xml.Linq;
using PosApi.Domain;

namespace PosApi.Services;

public class ParsedEInvoice
{
    public string? SellerTaxCode { get; set; }
    public string? SellerName { get; set; }
    public string? InvoiceSeries { get; set; }
    public string? InvoiceNumber { get; set; }
    public DateTime? InvoiceDate { get; set; }
    public decimal? TotalAmount { get; set; }
    public decimal? TotalTax { get; set; }
    public List<ParsedEInvoiceItem> Items { get; set; } = new();
    public List<string> Warnings { get; set; } = new();
}

public class ParsedEInvoiceItem
{
    public string Name { get; set; } = string.Empty;
    public string? Unit { get; set; }
    public decimal Qty { get; set; }
    public decimal UnitPrice { get; set; }
    public decimal Total { get; set; }
    public decimal TaxRate { get; set; }
    public bool IsNonGoods { get; set; }
    public string? TaxString { get; set; }
}

public static class EInvoiceParser
{
    private static XElement? FindElementByLocalName(XContainer container, string localName)
    {
        return container.Descendants()
            .FirstOrDefault(e => e.Name.LocalName.Equals(localName, StringComparison.OrdinalIgnoreCase) &&
                                 !e.Name.LocalName.Contains("Signature", StringComparison.OrdinalIgnoreCase) &&
                                 !e.Name.LocalName.Contains("DSCKS", StringComparison.OrdinalIgnoreCase));
    }

    private static IEnumerable<XElement> FindElementsByLocalName(XContainer container, string localName)
    {
        return container.Descendants()
            .Where(e => e.Name.LocalName.Equals(localName, StringComparison.OrdinalIgnoreCase) &&
                        !e.Name.LocalName.Contains("Signature", StringComparison.OrdinalIgnoreCase) &&
                        !e.Name.LocalName.Contains("DSCKS", StringComparison.OrdinalIgnoreCase));
    }

    private static string? GetElementValue(XContainer container, params string[] localNames)
    {
        foreach (var name in localNames)
        {
            var el = FindElementByLocalName(container, name);
            if (el != null && !string.IsNullOrWhiteSpace(el.Value))
            {
                return el.Value.Trim();
            }
        }
        return null;
    }

    private static decimal? ParseDecimal(string? val)
    {
        if (string.IsNullOrWhiteSpace(val)) return null;
        if (decimal.TryParse(val.Trim(), NumberStyles.Any, CultureInfo.InvariantCulture, out var result))
        {
            return result;
        }
        return null;
    }

    private static DateTime? ParseDate(string? val)
    {
        if (string.IsNullOrWhiteSpace(val)) return null;
        if (DateTime.TryParse(val.Trim(), CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var dt))
        {
            return DateTime.SpecifyKind(dt.ToUniversalTime(), DateTimeKind.Utc);
        }
        if (DateTime.TryParseExact(val.Trim(), new[] { "yyyy-MM-dd", "dd/MM/yyyy", "yyyyMMdd" }, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var dtExact))
        {
            return DateTime.SpecifyKind(dtExact.ToUniversalTime(), DateTimeKind.Utc);
        }
        return null;
    }

    private static (decimal rate, bool isExempt) ParseTaxRate(string? taxStr)
    {
        if (string.IsNullOrWhiteSpace(taxStr)) return (0m, false);
        var upper = taxStr.Trim().ToUpperInvariant();
        if (upper.Contains("KCT") || upper.Contains("KKKNT") || upper.Contains("KHÔNG CHịU"))
        {
            return (0m, true);
        }
        var match = Regex.Match(upper, @"([\d\.]+)");
        if (match.Success && decimal.TryParse(match.Groups[1].Value, NumberStyles.Any, CultureInfo.InvariantCulture, out var rate))
        {
            return (rate, false);
        }
        return (0m, false);
    }

    private static bool IsNonGoodsItem(string name, string? tchat)
    {
        if (tchat == "2" || tchat == "3") return true;
        var lower = name.ToLowerInvariant();
        if (lower.Contains("chiết khấu") || lower.Contains("khuyến mại") || lower.Contains("ghi chú") || lower.Contains("tặng kèm"))
        {
            return true;
        }
        return false;
    }

    public static ParsedEInvoice ParseXml(Stream xmlStream)
    {
        var settings = new XmlReaderSettings
        {
            DtdProcessing = DtdProcessing.Prohibit,
            XmlResolver = null
        };

        using var reader = XmlReader.Create(xmlStream, settings);
        var doc = XDocument.Load(reader, LoadOptions.PreserveWhitespace);

        var invoice = new ParsedEInvoice();

        // Seller info
        invoice.SellerTaxCode = GetElementValue(doc, "MST", "TaxCode", "NBMST");
        invoice.SellerName = GetElementValue(doc, "Ten", "NBanName", "TenNban");

        // Invoice metadata
        var khms = GetElementValue(doc, "KHMSHDon", "FormCode", "MauHDon");
        var kh = GetElementValue(doc, "KHHDon", "SerialCode", "KyHieu");
        invoice.InvoiceSeries = !string.IsNullOrEmpty(khms) && !string.IsNullOrEmpty(kh) ? $"{khms}-{kh}" : (kh ?? khms);
        invoice.InvoiceNumber = GetElementValue(doc, "SHDon", "InvoiceNo", "SoHDon");
        invoice.InvoiceDate = ParseDate(GetElementValue(doc, "NLap", "InvoiceDate", "NgayLap"));

        invoice.TotalAmount = ParseDecimal(GetElementValue(doc, "TgTTTBSo", "TotalAmount", "TongTienThanhToan", "TToan"));
        invoice.TotalTax = ParseDecimal(GetElementValue(doc, "TgTThue", "TotalTax", "TienThue"));

        // Line items
        var itemElements = FindElementsByLocalName(doc, "HHDVu").ToList();
        if (!itemElements.Any())
        {
            itemElements = FindElementsByLocalName(doc, "Item").ToList();
        }

        decimal calcGoodsTotal = 0m;
        foreach (var itemEl in itemElements)
        {
            var name = GetElementValue(itemEl, "THHDVu", "TenHHDVu", "ItemName", "Name") ?? string.Empty;
            var unit = GetElementValue(itemEl, "DVTinh", "Unit", "Dvt");
            var qty = ParseDecimal(GetElementValue(itemEl, "SLuong", "Quantity", "Soluong")) ?? 0m;
            var unitPrice = ParseDecimal(GetElementValue(itemEl, "DGia", "UnitPrice", "Dgia")) ?? 0m;
            var total = ParseDecimal(GetElementValue(itemEl, "ThTien", "Amount", "ThanhTien")) ?? (qty * unitPrice);
            var tchat = GetElementValue(itemEl, "TChat", "ItemType");
            var taxStr = GetElementValue(itemEl, "TSuat", "TaxRate", "Thuesuat");

            var (taxRate, isExempt) = ParseTaxRate(taxStr);
            var isNonGoods = IsNonGoodsItem(name, tchat);

            var parsedItem = new ParsedEInvoiceItem
            {
                Name = name,
                Unit = unit,
                Qty = qty,
                UnitPrice = unitPrice,
                Total = total,
                TaxRate = taxRate,
                IsNonGoods = isNonGoods,
                TaxString = taxStr
            };

            invoice.Items.Add(parsedItem);

            if (!isNonGoods)
            {
                calcGoodsTotal += total;
            }
        }

        if (invoice.TotalAmount.HasValue && Math.Abs(invoice.TotalAmount.Value - calcGoodsTotal) > 1m)
        {
            invoice.Warnings.Add($"Tổng tiền hóa đơn ({invoice.TotalAmount}) lệch so với tổng các dòng hàng ({calcGoodsTotal}).");
        }

        return invoice;
    }
}
