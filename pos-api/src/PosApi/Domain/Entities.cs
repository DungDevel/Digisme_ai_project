namespace PosApi.Domain;

// ─────────────────────────── Enums ───────────────────────────

public enum UserRole { Cashier = 0, Manager = 1, Accountant = 2, Admin = 3 }

public enum OrderStatus { Pending = 0, Completed = 1, Held = 2, Cancelled = 3, PartiallyReturned = 4 }

public enum PaymentMethod { Cash = 0, Debt = 1, VietQr = 2, BankTransfer = 3 }

public enum PaymentStatus { Pending = 0, Paid = 1, Failed = 2, Expired = 3 }

public enum SurchargeType { Percent = 0, Fixed = 1 }

public enum SurchargeApply { Auto = 0, Manual = 1 }

public enum DebtStatus { Open = 0, PartiallyPaid = 1, Settled = 2 }

public enum ShiftStatus { Open = 0, Closed = 1 }

public enum SupplierInvoiceStatus { PendingReview = 0, Confirmed = 1, Rejected = 2 }

public enum StockInStatus { Draft = 0, Confirmed = 1, Cancelled = 2 }

public enum LedgerRefType { Sale = 0, Return = 1, Purchase = 2, Adjustment = 3, OcrStockIn = 4 }

public enum BankTransactionStatus { Matched = 0, Unmatched = 1, Resolved = 2, Ignored = 3 }
public enum UnmatchedReason { NoOrderCode = 0, OrderNotFound = 1, OrderNotPending = 2, AmountMismatch = 3 }

// ─────────────────────────── Auth ───────────────────────────

public class User
{
    public int Id { get; set; }
    public string Username { get; set; } = string.Empty;      // unique
    public string FullName { get; set; } = string.Empty;
    public string Email { get; set; } = string.Empty;          // unique
    public string PasswordHash { get; set; } = string.Empty;
    public UserRole Role { get; set; } = UserRole.Cashier;
    public bool IsOwner { get; set; } = false;
    public bool IsActive { get; set; } = true;
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    public List<Shift> Shifts { get; set; } = new();
    public List<Order> Orders { get; set; } = new();
}

public class PasswordResetCode
{
    public int Id { get; set; }
    public int UserId { get; set; }
    public User User { get; set; } = null!;
    public string CodeHash { get; set; } = string.Empty;
    public DateTime ExpiresAt { get; set; }
    public DateTime? UsedAt { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
}

// ─────────────────────────── Catalog ───────────────────────────

public class Category
{
    public int Id { get; set; }
    public string Name { get; set; } = string.Empty;
    public bool IsActive { get; set; } = true;
    public List<Product> Products { get; set; } = new();
}

public class Unit
{
    public int Id { get; set; }
    public string Name { get; set; } = string.Empty;   // lon, lốc, thùng...
}

public class ProductUnit
{
    public int ProductId { get; set; }
    public Product Product { get; set; } = null!;
    public int UnitId { get; set; }
    public Unit Unit { get; set; } = null!;
    /// Quy đổi về đơn vị gốc: 1 unit này = X đơn vị gốc (gốc = 1)
    public decimal ConversionRate { get; set; } = 1m;
    public bool IsBase { get; set; }
    /// Barcode riêng cho đơn vị đóng gói (lốc/thùng); null nếu scan về đơn vị gốc
    public string? Barcode { get; set; }
}

public class Surcharge
{
    public int Id { get; set; }
    public string Name { get; set; } = string.Empty;      // VAT 10%, phí đóng gói, phụ thu Tết...
    public SurchargeType Type { get; set; }
    public decimal Value { get; set; }                    // % hoặc VNĐ
    public SurchargeApply ApplyMode { get; set; }
    public DateTime? ActiveFrom { get; set; }
    public DateTime? ActiveUntil { get; set; }            // cho phụ thu lễ/tết
    public bool IsActive { get; set; } = true;
}

public class Product
{
    public int Id { get; set; }
    public string Name { get; set; } = string.Empty;
    public int CategoryId { get; set; }
    public Category Category { get; set; } = null!;
    public string Barcode { get; set; } = string.Empty;   // unique
    public decimal CostPrice { get; set; }
    public decimal RetailPrice { get; set; }
    public decimal WholesalePrice { get; set; }
    public decimal MemberPrice { get; set; }
    /// decimal(18,3) — hỗ trợ hàng cân (kg: 0.250)
    public decimal MinStock { get; set; }
    /// Cache hiện giá — nguồn sự thật là StockLedger. decimal(18,3)
    public decimal CurrentStock { get; set; }
    /// true nếu bán lẻ theo cân (tối đa 3 chữ số thập phân)
    public bool IsWeighed { get; set; }
    public bool IsActive { get; set; } = true;
    public string? ImageUrl { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    public DateTime? UpdatedAt { get; set; }
    public List<ProductUnit> Units { get; set; } = new();
}

// ─────────────────────────── Customer / CRM ───────────────────────────

public class Customer
{
    public int Id { get; set; }
    public string Phone { get; set; } = string.Empty;     // unique
    public string Name { get; set; } = string.Empty;
    public string? Address { get; set; }
    public bool IsActive { get; set; } = true;
    /// Cờ VIP do CRM gán thủ công — floor chiết khấu VIP lên mức Gold khi Loyalty.Tier thấp hơn.
    public bool IsVip { get; set; }
    public int? CustomerGroupId { get; set; }
    public CustomerGroup? CustomerGroup { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    public LoyaltyAccount? Loyalty { get; set; }
    public List<Debt> Debts { get; set; } = new();
}

public class LoyaltyAccount
{
    public int Id { get; set; }
    public int CustomerId { get; set; }
    public Customer Customer { get; set; } = null!;
    public int Points { get; set; }
    public string Tier { get; set; } = "Silver";          // Silver / Gold / Platinum
    public decimal LifetimeSpend { get; set; }
    public List<PointTransaction> PointTransactions { get; set; } = new();
}

public enum PointTransactionType
{
    Earn = 1,
    Revoke = 2,
    Redeem = 3,
    RedeemRefund = 4
}

public class PointTransaction
{
    public int Id { get; set; }
    public int LoyaltyAccountId { get; set; }
    public LoyaltyAccount LoyaltyAccount { get; set; } = null!;
    public int OrderId { get; set; }
    public Order Order { get; set; } = null!;
    public int? ReturnRecordId { get; set; }
    public ReturnRecord? ReturnRecord { get; set; }
    public PointTransactionType Type { get; set; }
    public int Points { get; set; }           // Signed: positive for Earn/RedeemRefund, negative for Revoke/Redeem
    public int Shortfall { get; set; }        // If points insufficient on revoke
    public string? Note { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
}

public class Debt
{
    public int Id { get; set; }
    public int CustomerId { get; set; }
    public Customer Customer { get; set; } = null!;
    public decimal Amount { get; set; }
    public decimal PaidAmount { get; set; }
    public DebtStatus Status { get; set; } = DebtStatus.Open;
    public string? Note { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
}

public class SupplierDebt
{
    public int Id { get; set; }
    public int SupplierId { get; set; }
    public Supplier Supplier { get; set; } = null!;
    public decimal Amount { get; set; }
    public decimal PaidAmount { get; set; }
    public DebtStatus Status { get; set; } = DebtStatus.Open;
    public string? ReferenceType { get; set; }              // StockIn, SupplierInvoice, Manual
    public string? ReferenceId { get; set; }
    public int? StockInId { get; set; }
    public StockIn? StockIn { get; set; }
    public DateTime? DueDate { get; set; }
    public string? Note { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
}

// ─────────────────────────── Counter & PosDevice ───────────────────────────

public class Counter
{
    public int Id { get; set; }
    public string Code { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public bool IsDefault { get; set; } = false;
    public bool IsActive { get; set; } = true;
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    public List<PosDevice> PosDevices { get; set; } = new();
    public List<Shift> Shifts { get; set; } = new();
}

public class PosDevice
{
    public int Id { get; set; }
    public int CounterId { get; set; }
    public Counter Counter { get; set; } = null!;
    public string Code { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public bool IsActive { get; set; } = true;
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
}

// ─────────────────────────── Shift ───────────────────────────

public class Shift
{
    public int Id { get; set; }
    public int UserId { get; set; }
    public User User { get; set; } = null!;
    public int CounterId { get; set; }
    public Counter Counter { get; set; } = null!;
    public int? PosDeviceId { get; set; }
    public PosDevice? PosDevice { get; set; }
    public DateTime StartedAt { get; set; } = DateTime.UtcNow;
    public DateTime? EndedAt { get; set; }
    public ShiftStatus Status { get; set; } = ShiftStatus.Open;
    public decimal OpeningCash { get; set; }
    public decimal? ExpectedCash { get; set; }
    public decimal? CountedCash { get; set; }
    public decimal? Diff { get; set; }
    public decimal TransferSales { get; set; }
    public decimal? CountedTransfer { get; set; }
    public decimal? TransferDiff { get; set; }
    public string? DenominationsJson { get; set; }
    public string? Note { get; set; }
    public List<Order> Orders { get; set; } = new();
}

// ─────────────────────────── Orders ───────────────────────────

public class Order
{
    public int Id { get; set; }
    public string Code { get; set; } = string.Empty;      // unique, VD: INV-20260919-0001
    public int CashierId { get; set; }
    public User Cashier { get; set; } = null!;
    public int? CustomerId { get; set; }
    public Customer? Customer { get; set; }
    public int? ShiftId { get; set; }
    public Shift? Shift { get; set; }

    public decimal Subtotal { get; set; }
    public decimal Discount { get; set; }
    public decimal SurchargeTotal { get; set; }
    public decimal Vat { get; set; }
    public decimal ShippingFee { get; set; } = 0m;
    public decimal Total { get; set; }
    public PaymentMethod PaymentMethod { get; set; }
    public decimal PaidAmount { get; set; }
    public decimal Change { get; set; }
    public string DeliveryMethod { get; set; } = "instore";
    public OrderStatus Status { get; set; } = OrderStatus.Pending;
    public string? Note { get; set; }
    public int LoyaltyEarned { get; set; }
    public int LoyaltyRevoked { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    public DateTime? CompletedAt { get; set; }

    public List<OrderItem> Items { get; set; } = new();
    public List<Payment> Payments { get; set; } = new();
    public List<OrderImage> Images { get; set; } = new();
}

public class OrderImage
{
    public int Id { get; set; }
    public int OrderId { get; set; }
    public Order Order { get; set; } = null!;
    public string ImageUrl { get; set; } = string.Empty;
    public string ImageType { get; set; } = "Proof"; // Proof, Delivery, etc.
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
}

public class OrderItem
{
    public int Id { get; set; }
    public int OrderId { get; set; }
    public Order Order { get; set; } = null!;
    public int ProductId { get; set; }
    public Product Product { get; set; } = null!;
    public int? UnitId { get; set; }          // đơn vị đã bán (khác gốc thì có conversion)
    public decimal Qty { get; set; }          // quy về đơn vị gốc, decimal(18,3)
    public decimal UnitPrice { get; set; }    // đơn giá tại thời điểm bán (đơn vị gốc)
    public decimal LineDiscount { get; set; } = 0m;
    public decimal Vat { get; set; } = 0m;
    public decimal Surcharge { get; set; }
    public decimal Total { get; set; }
    public decimal ReturnedQty { get; set; }
    public bool Cancelled { get; set; }
}

public class HeldCart
{
    public int Id { get; set; }
    public int UserId { get; set; }
    public int? CustomerId { get; set; }
    public string Note { get; set; } = string.Empty;
    /// Snapshot giỏ: [{productId, unitId, qty, unitPrice}]
    public string ItemsJson { get; set; } = "[]";
    public decimal Subtotal { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    public DateTime? ResumedAt { get; set; }
}

// ─────────────────────────── Returns ───────────────────────────

public class ReturnRecord
{
    public int Id { get; set; }
    public string Code { get; set; } = string.Empty;      // PHTRA-...
    public int OrderId { get; set; }
    public Order Order { get; set; } = null!;
    public string? Reason { get; set; }
    public decimal TotalReturned { get; set; }
    public int CreatedBy { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    public List<ReturnItem> Items { get; set; } = new();
}

public class ReturnItem
{
    public int Id { get; set; }
    public int ReturnId { get; set; }
    public ReturnRecord Return { get; set; } = null!;
    public int OrderItemId { get; set; }
    public OrderItem OrderItem { get; set; } = null!;
    public decimal Qty { get; set; }
    public decimal UnitPrice { get; set; }
    public decimal Total { get; set; }
}

// ─────────────────────────── Stock ledger ───────────────────────────

/// Append-only — DB trigger chặn UPDATE/DELETE
public class StockLedgerEntry
{
    public long Id { get; set; }
    public int ProductId { get; set; }
    public Product Product { get; set; } = null!;
    public int? WarehouseId { get; set; }
    public Warehouse? Warehouse { get; set; }
    public decimal Qty { get; set; }           // ±, decimal(18,3)
    public decimal Balance { get; set; }       // running balance, decimal(18,3)
    public LedgerRefType RefType { get; set; }
    public string? RefId { get; set; }           // mã order / return / stock-in
    public string? Note { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
}

public class InventoryReconcileIssue
{
    public int Id { get; set; }
    public int ProductId { get; set; }
    public Product Product { get; set; } = null!;
    public decimal CurrentStock { get; set; }
    public decimal TotalWarehouseStock { get; set; }
    public decimal Diff { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
}

// ─────────────────────────── Audit ───────────────────────────

/// Append-only, bất biến (trigger chặn UPDATE/DELETE)
public class PosLog
{
    public long Id { get; set; }
    public string Action { get; set; } = string.Empty;   // ITEM_CANCELED, PRICE_OVERRIDDEN, DRAWER_OPENED_NO_SALE, REPRINT...
    public int? UserId { get; set; }
    public string? EntityType { get; set; }
    public string? EntityId { get; set; }
    public string? DetailJson { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
}

// ─────────────────────────── Payments (VietQR) ───────────────────────────

public class Payment
{
    public int Id { get; set; }
    public int OrderId { get; set; }
    public Order Order { get; set; } = null!;
    public PaymentMethod Method { get; set; }
    public decimal Amount { get; set; }
    public string? Reference { get; set; }        // mã VietQR / nội dung chuyển khoản
    public PaymentStatus Status { get; set; } = PaymentStatus.Pending;
    public DateTime? PaidAt { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
}

public class BankTransaction
{
    public int Id { get; set; }
    public string Provider { get; set; } = "SePay";
    public string ExternalId { get; set; } = string.Empty;
    public string AccountNumber { get; set; } = string.Empty;
    public decimal Amount { get; set; }
    public string? Content { get; set; }
    public string? ReferenceCode { get; set; }
    public DateTime TransactionDate { get; set; }
    public BankTransactionStatus Status { get; set; }
    public UnmatchedReason? UnmatchedReason { get; set; }
    public int? OrderId { get; set; }
    public Order? Order { get; set; }
    public DateTime? MatchedAt { get; set; }
    public int? ResolvedByUserId { get; set; }
    public User? ResolvedByUser { get; set; }
    public string? ResolutionNote { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
}

// ─────────────────────────── AI Vision: supplier invoice OCR ───────────────────────────

public class SupplierInvoice
{
    public int Id { get; set; }
    public string ImagePath { get; set; } = string.Empty;
    public string? SellerTaxCode { get; set; }
    public string? SellerName { get; set; }
    public string? InvoiceSeries { get; set; }
    public string? InvoiceNumber { get; set; }
    public DateTime? InvoiceDate { get; set; }
    public decimal? TotalAmount { get; set; }
    public decimal? TotalTax { get; set; }
    /// JSON do FastAPI trả hoặc XML parser: {items:[{name, unit, qty, unitPrice, total, taxRate, productId, suggestions}], overallConfidence}
    public string? OcrResultJson { get; set; }
    public decimal? OcrConfidence { get; set; }
    public SupplierInvoiceStatus Status { get; set; } = SupplierInvoiceStatus.PendingReview;
    public int? StockInId { get; set; }
    public int CreatedBy { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    public StockIn? StockIn { get; set; }
}

public class StockIn
{
    public int Id { get; set; }
    public string Code { get; set; } = string.Empty;      // PHNK-...
    /// P0-5: nullable — luồng OCR có thể tạo StockIn chưa gắn invoice NCC (hoặc nhập kho thủ công).
    /// Trước đây int non-nullable + OnDelete(SetNull) = mâu thuẫn (SetNull trên cột NOT NULL).
    public int? SupplierInvoiceId { get; set; }
    public SupplierInvoice? SupplierInvoice { get; set; }
    public int? SupplierId { get; set; }
    public Supplier? Supplier { get; set; }
    public string? SupplierName { get; set; }
    public int WarehouseId { get; set; }
    public Warehouse Warehouse { get; set; } = null!;
    public StockInStatus Status { get; set; } = StockInStatus.Draft;
    public bool IsBackfilled { get; set; } = false;
    public decimal Total { get; set; }
    public decimal PaidAmount { get; set; } = 0m;
    public DateTime? DueDate { get; set; }
    public PaymentMethod PaymentMethod { get; set; } = PaymentMethod.Cash;
    public string? Note { get; set; }
    public int CreatedBy { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    public List<StockInItem> Items { get; set; } = new();
}

public class StockInItem
{
    public int Id { get; set; }
    public int StockInId { get; set; }
    public StockIn StockIn { get; set; } = null!;
    public int ProductId { get; set; }
    public Product Product { get; set; } = null!;
    public decimal Qty { get; set; }
    public decimal UnitCost { get; set; }
    public decimal Total { get; set; }
    public decimal? CostBefore { get; set; }
    public decimal? CostAfter { get; set; }
}

// ─────────────────────────── CustomerGroup ───────────────────────────

public class CustomerGroup
{
    public int Id { get; set; }
    public string Code { get; set; } = string.Empty;      // unique, manual input
    public string Name { get; set; } = string.Empty;
    public bool IsSupplier { get; set; }                 // false = Customer Group, true = Supplier Group
    public decimal DefaultDiscountRate { get; set; }     // 0..100
    public int? ParentId { get; set; }
    public CustomerGroup? Parent { get; set; }
    public List<CustomerGroup> Children { get; set; } = new();
    public List<Customer> Customers { get; set; } = new();
    public List<Supplier> Suppliers { get; set; } = new();
    public bool IsActive { get; set; } = true;
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    public DateTime? UpdatedAt { get; set; }
}

// ─────────────────────────── Supplier ───────────────────────────

public class Supplier
{
    public int Id { get; set; }
    public string Code { get; set; } = string.Empty;      // VD: NCC-00001 (unique)
    public string Name { get; set; } = string.Empty;      // Unique case-insensitive giữa các active
    public string? Phone { get; set; }
    public string? Address { get; set; }
    public string? TaxCode { get; set; }
    public int? CustomerGroupId { get; set; }
    public CustomerGroup? CustomerGroup { get; set; }
    public bool IsActive { get; set; } = true;
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    public DateTime? UpdatedAt { get; set; }
}

// ─────────────────────────── Store setting ───────────────────────────

/// Dòng duy nhất (Id=1) — thông tin cửa hàng, KHÔNG hard-code trong API
public class StoreSetting
{
    public int Id { get; set; } = 1;
    public string StoreName { get; set; } = string.Empty;
    public string Address { get; set; } = string.Empty;
    public string StoreType { get; set; } = "Retail"; // "Retail" or "FandB"
    /// Tài khoản VietQR: ngân hàng + số tài khoản + tên người nhận
    public string VietQrBankCode { get; set; } = string.Empty;
    public string VietQrAccountNo { get; set; } = string.Empty;
    public string VietQrAccountName { get; set; } = string.Empty;
    /// Giá trong DB đã gồm VAT — đây là thuế suất % dùng để tách cột Vat hiển thị
    public decimal VatRatePercent { get; set; } = 10m;
    public decimal StockTakeAutoLimit { get; set; } = 200000m;
    public decimal StockTakeManagerLimit { get; set; } = 1000000m;
    public int? MaxCounters { get; set; }
    public int? MaxPosDevices { get; set; }
    public double? Latitude { get; set; }
    public double? Longitude { get; set; }
    public string? Province { get; set; }
    public string? LocationSource { get; set; } // "gps", "pin", "address", "manual"
    public DateTime? LocationConfirmedAt { get; set; }
    public DateTime UpdatedAt { get; set; } = DateTime.UtcNow;
}

// ─────────────────────────── Weather Daily ───────────────────────────

public class WeatherDaily
{
    public int Id { get; set; }
    public DateTime Date { get; set; }
    public string Kind { get; set; } = "Forecast";
    public decimal TempMax { get; set; }
    public decimal TempMin { get; set; }
    public decimal PrecipSum { get; set; }
    public decimal GustMax { get; set; }
    public string Source { get; set; } = "OpenMeteo";
    public DateTime FetchedAt { get; set; } = DateTime.UtcNow;
}

// ─────────────────────────── Idempotency ───────────────────────────

/// Chống tạo đơn/trả hàng trùng khi client retry (F9, network retry)
public class IdempotencyRecord
{
    public string Key { get; set; } = string.Empty;          // header Idempotency-Key
    public int UserId { get; set; }
    public string Endpoint { get; set; } = string.Empty;     // vd: POST /api/v1/orders
    public string? RequestHash { get; set; }                 // hash của request body
    public string? ResultJson { get; set; }                  // response của lần chạy đầu
    public int StatusCode { get; set; } = 200;
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    public DateTime ExpiresAt { get; set; }
}

// ─────────────────────────── Invoice numbering ───────────────────────────

/// Counter mã đơn INV-yyyymmdd-nnnn theo ngày (UTC).
/// Row lock (upsert ... RETURNING) → nnnn không trùng khi concurrent.
public class InvoiceDayCounter
{
    public string Day { get; set; } = string.Empty;          // yyyy-MM-dd (UTC)
    public int N { get; set; }
}

// ─────────────────────────── F&B (Phân hệ D) ───────────────────────────

public enum TableStatus { Available = 0, Occupied = 1, Reserved = 2, Locked = 3 }

public enum RoomStatus { Available = 0, Occupied = 1, Maintenance = 2 }

public class Area
{
    public int Id { get; set; }
    public string Code { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public string? Description { get; set; }
    public int SortOrder { get; set; }
    public bool IsActive { get; set; } = true;
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    public DateTime? UpdatedAt { get; set; }
    public List<Table> Tables { get; set; } = new();
}

public class Table
{
    public int Id { get; set; }
    public string Code { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public int AreaId { get; set; }
    public Area Area { get; set; } = null!;
    public int Capacity { get; set; } = 4;
    public TableStatus Status { get; set; } = TableStatus.Available;
    public int? CurrentOrderId { get; set; }
    public Order? CurrentOrder { get; set; }
    public bool IsActive { get; set; } = true;
}

public class Room
{
    public int Id { get; set; }
    public string Code { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public decimal HourlyRate { get; set; }
    public RoomStatus Status { get; set; } = RoomStatus.Available;
    public DateTime? StartTime { get; set; }
    public int? CurrentOrderId { get; set; }
    public Order? CurrentOrder { get; set; }
    public bool IsActive { get; set; } = true;
}

public class ProductRecipe
{
    public int Id { get; set; }
    public int ProductId { get; set; }
    public Product Product { get; set; } = null!;
    public int IngredientId { get; set; }
    public Product Ingredient { get; set; } = null!;
    public decimal Qty { get; set; }
    public int? UnitId { get; set; }
    public Unit? Unit { get; set; }
}

// ─────────────────────────── Multi-warehouse (Đa kho) ───────────────────────────

public enum TransferStatus { Draft = 0, Completed = 1, Cancelled = 2 }
public enum StockTakeStatus { Draft = 0, Completed = 1, Cancelled = 2 }
public enum SupplierReturnStatus { Draft = 0, Completed = 1, Cancelled = 2 }

public class Warehouse
{
    public int Id { get; set; }
    public string Code { get; set; } = string.Empty;      // WH-01 (unique)
    public string Name { get; set; } = string.Empty;
    public string? Address { get; set; }
    public bool IsDefault { get; set; }
    public bool IsActive { get; set; } = true;
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    public DateTime? UpdatedAt { get; set; }
    public List<WarehouseStock> WarehouseStocks { get; set; } = new();
}

public class WarehouseStock
{
    public long Id { get; set; }
    public int WarehouseId { get; set; }
    public Warehouse Warehouse { get; set; } = null!;
    public int ProductId { get; set; }
    public Product Product { get; set; } = null!;
    public decimal Stock { get; set; }
    public DateTime? UpdatedAt { get; set; }
}

public class WarehouseTransfer
{
    public int Id { get; set; }
    public string Code { get; set; } = string.Empty;      // WHT-...
    public int FromWarehouseId { get; set; }
    public Warehouse FromWarehouse { get; set; } = null!;
    public int ToWarehouseId { get; set; }
    public Warehouse ToWarehouse { get; set; } = null!;
    public TransferStatus Status { get; set; } = TransferStatus.Draft;
    public string? Note { get; set; }
    public int CreatedBy { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    public List<WarehouseTransferItem> Items { get; set; } = new();
}

public class WarehouseTransferItem
{
    public int Id { get; set; }
    public int WarehouseTransferId { get; set; }
    public WarehouseTransfer WarehouseTransfer { get; set; } = null!;
    public int ProductId { get; set; }
    public Product Product { get; set; } = null!;
    public decimal Qty { get; set; }
    public decimal UnitCost { get; set; }
}

public class StockTake
{
    public int Id { get; set; }
    public string Code { get; set; } = string.Empty;      // ST-...
    public int WarehouseId { get; set; }
    public Warehouse Warehouse { get; set; } = null!;
    public StockTakeStatus Status { get; set; } = StockTakeStatus.Draft;
    public string? Note { get; set; }
    public int CreatedBy { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    public decimal? TotalDeltaValue { get; set; }
    public string? ApprovalLevel { get; set; }
    public int? ConfirmedBy { get; set; }
    public DateTime? ConfirmedAt { get; set; }
    public List<StockTakeItem> Items { get; set; } = new();
}

public class StockTakeItem
{
    public int Id { get; set; }
    public int StockTakeId { get; set; }
    public StockTake StockTake { get; set; } = null!;
    public int ProductId { get; set; }
    public Product Product { get; set; } = null!;
    public decimal SystemQty { get; set; }
    public decimal ActualQty { get; set; }
    public decimal DeltaQty { get; set; }
}

public class SupplierReturn
{
    public int Id { get; set; }
    public string Code { get; set; } = string.Empty;      // SR-...
    public int SupplierId { get; set; }
    public Supplier Supplier { get; set; } = null!;
    public int WarehouseId { get; set; }
    public Warehouse Warehouse { get; set; } = null!;
    public decimal Total { get; set; }
    public SupplierReturnStatus Status { get; set; } = SupplierReturnStatus.Draft;
    public string? Note { get; set; }
    public int CreatedBy { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    public List<SupplierReturnItem> Items { get; set; } = new();
}

public class SupplierReturnItem
{
    public int Id { get; set; }
    public int SupplierReturnId { get; set; }
    public SupplierReturn SupplierReturn { get; set; } = null!;
    public int ProductId { get; set; }
    public Product Product { get; set; } = null!;
    public decimal Qty { get; set; }
    public decimal UnitCost { get; set; }
    public decimal Total { get; set; }
}

// ─────────────────────────── Finance (Tài chính & Sổ quỹ) ───────────────────────────

public enum CashVoucherType { Receipt = 0, Payment = 1 }
public enum PartnerType { Customer = 0, Supplier = 1, Other = 2 }
public enum CashVoucherStatus { Draft = 0, Confirmed = 1, Cancelled = 2 }

public class CashVoucher
{
    public int Id { get; set; }
    public string Code { get; set; } = string.Empty;      // PT-... or PC-...
    public CashVoucherType Type { get; set; }
    public PartnerType PartnerType { get; set; }
    public int? PartnerId { get; set; }
    public decimal Amount { get; set; }
    public PaymentMethod PaymentMethod { get; set; } = PaymentMethod.Cash;
    public string? ReferenceType { get; set; }              // Order, StockIn, SupplierReturn, Manual, etc.
    public string? ReferenceId { get; set; }
    public int? ShiftId { get; set; }
    public Shift? Shift { get; set; }
    public string? Note { get; set; }
    public CashVoucherStatus Status { get; set; } = CashVoucherStatus.Draft;
    public int CreatedBy { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    public DateTime? ConfirmedAt { get; set; }
}

public class CashLedgerEntry
{
    public long Id { get; set; }
    public decimal Amount { get; set; }                     // Positive for cash in, negative for cash out
    public decimal Balance { get; set; }                    // Running cash balance
    public PaymentMethod PaymentMethod { get; set; } = PaymentMethod.Cash;
    public string RefType { get; set; } = string.Empty;     // CashVoucher, OrderPayment, etc.
    public string? RefId { get; set; }
    public string? Note { get; set; }
    public int CreatedBy { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
}
