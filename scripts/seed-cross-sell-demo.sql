BEGIN;

DO $$
DECLARE
    existing_count INT;
    cashier_id INT;
    i INT;
    b_idx INT;
    prod1 INT;
    prod2 INT;
    price1 NUMERIC;
    price2 NUMERIC;
    qty1 NUMERIC;
    qty2 NUMERIC;
    tot1 NUMERIC;
    tot2 NUMERIC;
    order_subtotal NUMERIC;
    new_order_id INT;
    code_str TEXT;
    order_date TIMESTAMP;
    noise_prod INT;
    noise_price NUMERIC;
    noise_qty NUMERIC;
    noise_tot NUMERIC;
BEGIN
    SELECT COUNT(*) INTO existing_count FROM "Orders" WHERE "Note" = 'DEMO-SEED';
    IF existing_count > 0 THEN
        RAISE NOTICE 'Phát hiện đã có % đơn hàng DEMO-SEED trong DB. Không thực hiện seed để tránh nhân đôi.', existing_count;
        RETURN;
    END IF;

    SELECT "Id" INTO cashier_id FROM "Users" WHERE "Id" = 12;
    IF cashier_id IS NULL THEN
        RAISE EXCEPTION 'Không tìm thấy user nào trong bảng Users.';
    END IF;

    PERFORM setseed(0.42);

    FOR i IN 1..150 LOOP
        b_idx := (i - 1) % 4;

        IF b_idx = 0 THEN
            prod1 := 8; prod2 := 3;
        ELSIF b_idx = 1 THEN
            prod1 := 9; prod2 := 4;
        ELSIF b_idx = 2 THEN
            prod1 := 5; prod2 := 11;
        ELSE
            prod1 := 10; prod2 := 17;
        END IF;

        SELECT "RetailPrice" INTO price1 FROM "Products" WHERE "Id" = prod1;
        SELECT "RetailPrice" INTO price2 FROM "Products" WHERE "Id" = prod2;

        qty1 := floor(random() * 3 + 1)::NUMERIC;
        qty2 := floor(random() * 3 + 1)::NUMERIC;
        tot1 := price1 * qty1;
        tot2 := price2 * qty2;

        order_subtotal := tot1 + tot2;
        code_str := 'DEMO-' || lpad(i::TEXT, 4, '0');
        order_date := NOW() - (random() * interval '30 days');

        INSERT INTO "Orders" ("Code", "CashierId", "Subtotal", "Discount", "SurchargeTotal", "Vat", "ShippingFee", "Total", "PaymentMethod", "PaidAmount", "Change", "DeliveryMethod", "Status", "Note", "LoyaltyEarned", "LoyaltyRevoked", "CreatedAt", "CompletedAt")
        VALUES (code_str, cashier_id, order_subtotal, 0, 0, 0, 0, order_subtotal, 0, order_subtotal, 0, 'instore', 1, 'DEMO-SEED', 0, 0, order_date, order_date)
        RETURNING "Id" INTO new_order_id;

        INSERT INTO "OrderItems" ("OrderId", "ProductId", "Qty", "UnitPrice", "LineDiscount", "Vat", "Surcharge", "Total", "ReturnedQty", "Cancelled")
        VALUES (new_order_id, prod1, qty1, price1, 0, 0, 0, tot1, 0, false);

        INSERT INTO "OrderItems" ("OrderId", "ProductId", "Qty", "UnitPrice", "LineDiscount", "Vat", "Surcharge", "Total", "ReturnedQty", "Cancelled")
        VALUES (new_order_id, prod2, qty2, price2, 0, 0, 0, tot2, 0, false);

        IF i <= 30 THEN
            SELECT "Id", "RetailPrice" INTO noise_prod, noise_price FROM "Products" WHERE "IsActive" = true AND "CurrentStock" > 0 AND "Id" NOT IN (prod1, prod2) ORDER BY random() LIMIT 1;
            IF FOUND THEN
                noise_qty := floor(random() * 2 + 1)::NUMERIC;
                noise_tot := noise_price * noise_qty;
                UPDATE "Orders" SET "Subtotal" = "Subtotal" + noise_tot, "Total" = "Total" + noise_tot, "PaidAmount" = "PaidAmount" + noise_tot WHERE "Id" = new_order_id;
                INSERT INTO "OrderItems" ("OrderId", "ProductId", "Qty", "UnitPrice", "LineDiscount", "Vat", "Surcharge", "Total", "ReturnedQty", "Cancelled")
                VALUES (new_order_id, noise_prod, noise_qty, noise_price, 0, 0, 0, noise_tot, 0, false);
            END IF;
        END IF;
    END LOOP;

    RAISE NOTICE 'Đã seed thành công 150 đơn hàng DEMO-SEED.';
END $$;

-- Check order count inside transaction before commit/rollback
DO $$
DECLARE
    cnt INT;
    item_cnt INT;
BEGIN
    SELECT COUNT(*) INTO cnt FROM "Orders";
    SELECT COUNT(*) INTO item_cnt FROM "OrderItems" oi JOIN "Orders" o ON oi."OrderId" = o."Id" WHERE o."Note" = 'DEMO-SEED';
    RAISE NOTICE 'Số đơn hàng trong transaction: %, Số dòng OrderItems của DEMO-SEED: %', cnt, item_cnt;
END $$;

\if :{?dry}
    \if :dry
        \echo 'DRY RUN (-v dry=1): Rolling back transaction.'
        ROLLBACK;
    \else
        \echo 'Committing transaction.'
        COMMIT;
    \endif
\else
    \echo 'Committing transaction.'
    COMMIT;
\endif
