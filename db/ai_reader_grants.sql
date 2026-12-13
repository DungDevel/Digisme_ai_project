-- Danh sách bảng whitelist dựa trên các function Copilot dự kiến, chạy bằng ai_reader.
-- Thêm Returns và ReturnItems vì các hàm tính doanh thu thuần và top sản phẩm cần trừ đi hàng trả lại.
-- Khách hàng, công nợ khách, người dùng, ca, phiếu thu chi: chỉ cấp từng cột cần dùng.
-- Không cấp số điện thoại, địa chỉ, email, mật khẩu.

BEGIN;

-- 1. Revoke all existing table privileges from ai_reader
REVOKE ALL ON ALL TABLES IN SCHEMA public FROM ai_reader;

-- 2. Revoke default privileges
ALTER DEFAULT PRIVILEGES FOR ROLE pos_user IN SCHEMA public REVOKE SELECT ON TABLES FROM ai_reader;

-- 3. Grant SELECT strictly on whitelist tables with existence verification
DO $$
DECLARE
    tbl text;
    whitelist text[] := ARRAY[
        'Orders', 'OrderItems', 'Products', 'Categories',
        'StockLedger', 'StockIns', 'StockInItems', 'Suppliers',
        'SupplierInvoices', 'SupplierDebts', 'WarehouseStocks', 'WeatherDailies',
        'Returns', 'ReturnItems'
    ];
BEGIN
    FOREACH tbl IN ARRAY whitelist
    LOOP
        IF NOT EXISTS (
            SELECT 1 FROM information_schema.tables
            WHERE table_schema = 'public' AND table_name = tbl
        ) THEN
            RAISE EXCEPTION 'Whitelist table % does not exist in public schema!', tbl;
        END IF;

        EXECUTE format('GRANT SELECT ON TABLE public.%I TO ai_reader;', tbl);
    END LOOP;
END $$;

-- 4. Cấp theo cột
GRANT SELECT ("Id", "Name", "IsVip", "IsActive", "CreatedAt") ON public."Customers" TO ai_reader;
GRANT SELECT ("Id", "CustomerId", "Amount", "PaidAmount", "Status", "CreatedAt") ON public."Debts" TO ai_reader;
GRANT SELECT ("Id", "FullName", "Role", "IsActive") ON public."Users" TO ai_reader;
GRANT SELECT ("Id", "UserId", "StartedAt", "EndedAt", "Status", "OpeningCash") ON public."Shifts" TO ai_reader;
GRANT SELECT ("Id", "Type", "Amount", "Status", "CreatedAt") ON public."CashVouchers" TO ai_reader;

COMMIT;
