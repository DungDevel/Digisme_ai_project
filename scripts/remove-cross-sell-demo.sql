BEGIN;

DO $$
DECLARE
    deleted_items INT;
    deleted_orders INT;
BEGIN
    DELETE FROM "OrderItems"
    WHERE "OrderId" IN (
        SELECT "Id" FROM "Orders" WHERE "Note" = 'DEMO-SEED'
    );
    GET DIAGNOSTICS deleted_items = ROW_COUNT;

    DELETE FROM "Orders"
    WHERE "Note" = 'DEMO-SEED';
    GET DIAGNOSTICS deleted_orders = ROW_COUNT;

    RAISE NOTICE 'Đã xóa % đơn hàng và % dòng OrderItems có Note = DEMO-SEED.', deleted_orders, deleted_items;
END $$;

COMMIT;
