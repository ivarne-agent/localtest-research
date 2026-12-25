-- Run from outside after Access Management's init job (RunInitOnly=true), against its database, as the owner or a
-- superuser. The EF migrations grant table privileges to platform_authorization (CustomMigrationsSqlGenerator,
-- TableGrantConstants.Roles) and USAGE on ingest, consent, accessmanagement and delegation, but not USAGE on the
-- schemas dbo and dbo_history, so a non-superuser application role gets "42501 permission denied for schema dbo".
-- The stack's postgres-init/45-access-management.sh hides this by making platform_authorization SUPERUSER (M14).
GRANT USAGE ON SCHEMA dbo, dbo_history TO platform_authorization;
