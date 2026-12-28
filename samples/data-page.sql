-- Demo database for samples/data-page.oworld.json: a made-up shop. The same script runs on SQL Server and PostgreSQL.
-- Create an empty database (e.g. "shop"), run this script in it, then in ObjectWorld add a secret (Tools > Secrets)
-- named "shop-mssql" or "shop-postgres" with its connection string, such as:
--   SQL Server:  Server=localhost;Database=shop;User ID=shop_reader;Password=...;TrustServerCertificate=true
--   PostgreSQL:  Host=localhost;Database=shop;Username=shop_reader;Password=...
-- Use a login that can only read: that is the real protection. The sample's connections are read-only as well.

CREATE TABLE statuses (id int NOT NULL PRIMARY KEY, name varchar(50) NOT NULL);
CREATE TABLE customers (id int NOT NULL PRIMARY KEY, name varchar(100) NOT NULL, email varchar(200));
CREATE TABLE products (id int NOT NULL PRIMARY KEY, name varchar(100) NOT NULL);
CREATE TABLE carriers (id int NOT NULL PRIMARY KEY, name varchar(100) NOT NULL);

CREATE TABLE orders (
    id int NOT NULL PRIMARY KEY,
    order_number varchar(20) NOT NULL UNIQUE,
    store varchar(50) NOT NULL,
    order_year int NOT NULL,
    customer_id int NOT NULL REFERENCES customers (id),
    shipping_customer_id int REFERENCES customers (id),
    status_id int NOT NULL REFERENCES statuses (id),
    total decimal(12, 2) NOT NULL
);
CREATE INDEX ix_orders_customer ON orders (customer_id);

CREATE TABLE order_lines (
    order_id int NOT NULL REFERENCES orders (id),
    line_no int NOT NULL,
    product_id int NOT NULL REFERENCES products (id),
    quantity int NOT NULL,
    PRIMARY KEY (order_id, line_no)
);

CREATE TABLE shipments (
    id int NOT NULL PRIMARY KEY,
    carrier_id int NOT NULL REFERENCES carriers (id),
    status_id int NOT NULL REFERENCES statuses (id),
    weight decimal(8, 3)
);

CREATE TABLE order_shipments (
    order_id int NOT NULL REFERENCES orders (id),
    shipment_id int NOT NULL REFERENCES shipments (id),
    PRIMARY KEY (order_id, shipment_id)
);

CREATE TABLE shipment_events (
    id int NOT NULL PRIMARY KEY,
    shipment_id int NOT NULL REFERENCES shipments (id),
    message varchar(200) NOT NULL
);
CREATE INDEX ix_shipment_events ON shipment_events (shipment_id);

-- No foreign key: entity_id points at whatever entity_type says. The sample's data map knows.
CREATE TABLE import_messages (id int NOT NULL PRIMARY KEY, entity_type varchar(20) NOT NULL, entity_id int NOT NULL, message varchar(200) NOT NULL);
CREATE INDEX ix_import_messages ON import_messages (entity_id);

INSERT INTO statuses VALUES (1, 'New'), (2, 'Sent'), (3, 'Failed');
INSERT INTO customers VALUES (42, 'Example Ltd', 'post@example.com'), (43, 'Sample Stores', NULL);
INSERT INTO products VALUES (1, 'Kettle'), (2, 'Teapot'), (3, 'Tea, 250 g');
INSERT INTO carriers VALUES (5, 'Quick Parcels'), (6, 'Slow Boats');
INSERT INTO orders VALUES
    (1042, 'A-1042', 'North', 2026, 42, 43, 3, 74.50),
    (1043, 'A-1043', 'North', 2026, 42, NULL, 1, 29.00),
    (1044, 'B-1', 'South', 2026, 43, 43, 2, 145.00);
INSERT INTO order_lines VALUES (1042, 1, 1, 2), (1042, 2, 3, 4), (1043, 1, 2, 1), (1044, 1, 2, 5);
INSERT INTO shipments VALUES (77, 5, 3, 1.5), (78, 6, 2, 0.5);
INSERT INTO order_shipments VALUES (1042, 77), (1042, 78), (1044, 78);
INSERT INTO shipment_events VALUES (1, 77, 'Picked up'), (2, 77, 'Lost on the way'), (3, 78, 'Picked up');
INSERT INTO import_messages VALUES (1, 'order', 1042, 'Imported'), (2, 'order', 1042, 'The carrier refused it'), (3, 'customer', 42, 'Imported');
