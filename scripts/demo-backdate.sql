-- OPTIONAL, for demo data only. Run once AFTER scripts/seed-demo.mjs, on the DEMO organisation's database.
--
-- The seeder creates everything "today", so the per-month charts (assets added, hand-overs, work raised/finished) would be one tall bar.
-- This spreads the creation/assignment/work-order dates over the last ~11 months, deterministically, so those charts have a shape.
-- It touches only created_at / assigned_at / completed_at style columns of rows made by the seeder (tag prefixes below and the demo work orders);
-- the append-only timeline (asset_events) and depreciation figures are untouched, so the audit trail still says "created today".
-- Never run this on a database that holds real data.
--
--   psql "$DATABASE_URL" -f scripts/demo-backdate.sql      (or paste into the Coolify database terminal)

BEGIN;

WITH ranked AS (
  SELECT id, row_number() OVER (ORDER BY tag) AS rn
  FROM assets
  WHERE tag ~ '^(IT|NET|VEH|MCH|FUR|OFC|BLD)-'
)
UPDATE assets a
SET created_at = date_trunc('day', now()) - (((r.rn * 13) % 330) || ' days')::interval,
    updated_at = now()
FROM ranked r
WHERE a.id = r.id;

WITH ranked AS (
  SELECT id, returned_at, row_number() OVER (ORDER BY assigned_at, id) AS rn FROM asset_assignments
)
UPDATE asset_assignments x
SET assigned_at = date_trunc('day', now()) - (((r.rn * 17) % 300 + 20) || ' days')::interval,
    returned_at = CASE WHEN r.returned_at IS NULL THEN NULL ELSE date_trunc('day', now()) - (((r.rn * 17) % 300) || ' days')::interval END
FROM ranked r
WHERE x.id = r.id;

WITH ranked AS (
  SELECT id, completed_at, row_number() OVER (ORDER BY created_at, id) AS rn FROM work_orders
)
UPDATE work_orders w
SET created_at = date_trunc('day', now()) - (((r.rn * 29) % 280 + 7) || ' days')::interval,
    started_at = CASE WHEN w.started_at IS NULL THEN NULL ELSE date_trunc('day', now()) - (((r.rn * 29) % 280 + 5) || ' days')::interval END,
    completed_at = CASE WHEN r.completed_at IS NULL THEN NULL ELSE date_trunc('day', now()) - (((r.rn * 29) % 280 + 2) || ' days')::interval END
FROM ranked r
WHERE w.id = r.id;

UPDATE work_order_costs c
SET created_at = w.completed_at
FROM work_orders w
WHERE c.work_order_id = w.id AND w.completed_at IS NOT NULL;

UPDATE asset_requests SET created_at = created_at - interval '12 days';

COMMIT;
