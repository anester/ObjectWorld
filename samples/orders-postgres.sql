-- Demo database for samples/orders.oworld.json (PostgreSQL).
-- Create a database (e.g. "orders"), run this script, then in ObjectWorld add a secret named
-- "orders-db" with a connection string such as:
--   Host=localhost;Database=orders;Username=orders_reader;Password=...
-- A login that can only read is recommended; the sample's connection is read-only as well.

CREATE TABLE IF NOT EXISTS orders (
    id        SERIAL PRIMARY KEY,
    customer  TEXT        NOT NULL,
    total     NUMERIC(10, 2),
    status    TEXT        NOT NULL,
    created   TIMESTAMP   NOT NULL DEFAULT now()
);

INSERT INTO orders (customer, total, status, created) VALUES
    ('Ada Lovelace',     129.90, 'open',    '2026-11-28 09:15'),
    ('Charles Babbage',   42.00, 'open',    '2026-11-29 14:02'),
    ('Grace Hopper',     310.25, 'shipped', '2026-11-30 11:40'),
    ('Alan Turing',       18.75, 'open',    '2026-12-01 16:20'),
    ('Katherine Johnson', 99.99, 'shipped', '2026-12-02 08:05'),
    ('Edsger Dijkstra',  250.00, 'open',    '2026-12-02 17:45'),
    ('Barbara Liskov',    64.10, 'cancelled', '2026-12-03 10:30');

-- Optional: a login that can only read.
-- CREATE ROLE orders_reader LOGIN PASSWORD 'change-me';
-- GRANT CONNECT ON DATABASE orders TO orders_reader;
-- GRANT USAGE ON SCHEMA public TO orders_reader;
-- GRANT SELECT ON orders TO orders_reader;
