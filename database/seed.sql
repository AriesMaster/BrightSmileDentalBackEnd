-- Synthetic local-only examples. Never run against production.
BEGIN;
INSERT INTO "Services" ("Name","Description","Price") VALUES ('Demo consultation','Fictional service',350);
COMMIT;
