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

-- finished work: within the last ~8 weeks, so "finished (30 days)" and the average repair time show real numbers
WITH ranked AS (
  SELECT id, row_number() OVER (ORDER BY created_at, id) AS rn FROM work_orders WHERE completed_at IS NOT NULL
)
UPDATE work_orders w
SET created_at = date_trunc('day', now()) - (((r.rn * 9) % 50 + 6) || ' days')::interval + interval '8 hours',
    started_at = date_trunc('day', now()) - (((r.rn * 9) % 50 + 5) || ' days')::interval + interval '9 hours',
    completed_at = date_trunc('day', now()) - (((r.rn * 9) % 50 + 5 - (1 + r.rn % 3)) || ' days')::interval + interval '15 hours',
    closed_at = CASE WHEN w.closed_at IS NULL THEN NULL ELSE date_trunc('day', now()) - (((r.rn * 9) % 50 + 5 - (1 + r.rn % 3)) || ' days')::interval + interval '17 hours' END
FROM ranked r
WHERE w.id = r.id;

-- preventive jobs that were finished were due the day after they were done (on time)
UPDATE work_orders SET due_date = (completed_at + interval '1 day')::date WHERE kind = 'Preventive' AND completed_at IS NOT NULL;

-- work still open: raised in the last few weeks
WITH ranked AS (
  SELECT id, row_number() OVER (ORDER BY created_at, id) AS rn FROM work_orders WHERE completed_at IS NULL
)
UPDATE work_orders w
SET created_at = date_trunc('day', now()) - (((r.rn * 7) % 24 + 2) || ' days')::interval + interval '8 hours',
    started_at = CASE WHEN w.started_at IS NULL THEN NULL ELSE date_trunc('day', now()) - (((r.rn * 7) % 24 + 1) || ' days')::interval + interval '10 hours' END
FROM ranked r
WHERE w.id = r.id;

UPDATE work_order_costs c
SET created_at = w.completed_at
FROM work_orders w
WHERE c.work_order_id = w.id AND w.completed_at IS NOT NULL;

UPDATE asset_requests SET created_at = created_at - interval '12 days';

-- people: the demo accounts made today join over the past year, so the user-growth chart has a curve (only accounts created in the last 2 days)
WITH ranked AS (
  SELECT id, row_number() OVER (ORDER BY created_at, email) AS rn FROM users WHERE created_at > now() - interval '2 days'
)
UPDATE users u
SET created_at = date_trunc('day', now()) - (((r.rn * 23) % 330 + 3) || ' days')::interval
FROM ranked r
WHERE u.id = r.id;

-- one loan that is already past its return date (the API refuses a return date in the past), so "overdue returns" has an example
UPDATE asset_assignments SET due_date = (now() - interval '6 days')::date
WHERE id = (SELECT id FROM asset_assignments WHERE returned_at IS NULL AND due_date IS NOT NULL ORDER BY due_date, id LIMIT 1);

COMMIT;
