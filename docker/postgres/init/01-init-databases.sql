-- Ensure isolated integration test database exists alongside dev database
SELECT 'CREATE DATABASE findesk_test OWNER findesk'
WHERE NOT EXISTS (SELECT FROM pg_database WHERE datname = 'findesk_test')\gexec

\c findesk_dev
CREATE EXTENSION IF NOT EXISTS pg_trgm;
CREATE EXTENSION IF NOT EXISTS unaccent;

\c findesk_test
CREATE EXTENSION IF NOT EXISTS pg_trgm;
CREATE EXTENSION IF NOT EXISTS unaccent;
