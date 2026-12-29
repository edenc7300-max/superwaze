-- V012: Remove hardcoded 'אשדוד' default from preferred_city.
-- New users will get empty string, meaning no city filter (all stores visible).
-- Existing users keep their current preferred_city value.

ALTER TABLE "AspNetUsers"
    ALTER COLUMN preferred_city SET DEFAULT '';

-- Update any users who still have the old hardcoded 'אשדוד' default
-- so they see the full nationwide store list.
-- (Only affects test/demo users created before this migration.)
UPDATE "AspNetUsers"
    SET preferred_city = ''
    WHERE preferred_city = 'אשדוד';
