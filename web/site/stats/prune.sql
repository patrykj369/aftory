-- SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
-- Removes statistics older than 12 months, as the privacy page says (docs/109).
\set old 'now() - interval \'12 months\''
BEGIN;
DELETE FROM event_data WHERE created_at < :old;
DELETE FROM session_data WHERE created_at < :old;
DELETE FROM website_event WHERE created_at < :old;
DELETE FROM session_link WHERE created_at < :old;
DELETE FROM session s WHERE created_at < :old AND NOT EXISTS (SELECT 1 FROM website_event e WHERE e.session_id = s.session_id);
COMMIT;
