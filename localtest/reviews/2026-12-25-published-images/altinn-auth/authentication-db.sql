-- Authentication's database and roles, created from outside with psql variables admin_password and password
-- (psql -v admin_password=... -v password=...). Neither role is a superuser. The names are upstream's: its Yuniql migrations
-- hard-code auth_authentication (v0.00/05-setup-grants.sql), and the default privileges
-- (Migration/v0.16/01-default_privileges.sql, v0.20/01-alter-grants.sql) grant what the application role needs.
CREATE ROLE auth_authentication_admin WITH LOGIN PASSWORD :'admin_password';
CREATE ROLE auth_authentication WITH LOGIN PASSWORD :'password';
CREATE DATABASE pubauth_authenticationdb OWNER auth_authentication_admin;
