-- Nilo production database users. Run once as sa via the db-init service:
--   sqlcmd -S sqlserver,1433 -U sa -P <sa-password> -C -b -i 001-create-app-users.sql \
--     -v NILO_DB_MIGRATOR_PASSWORD=<generated> NILO_DB_APP_PASSWORD=<generated>
-- Idempotent: re-running creates what is missing and resets login passwords
-- from the supplied variables. Passwords must satisfy SQL Server complexity
-- (mixed case + digit/symbol, 32 random alphanumeric characters is fine).

USE master;
GO

IF DB_ID(N'Nilo') IS NULL
BEGIN
    CREATE DATABASE Nilo;
END
GO

USE Nilo;
GO

IF NOT EXISTS (SELECT 1 FROM sys.sql_logins WHERE name = N'nilo_migrator')
BEGIN
    CREATE LOGIN nilo_migrator WITH PASSWORD = '$(NILO_DB_MIGRATOR_PASSWORD)', CHECK_POLICY = ON;
END
ELSE
BEGIN
    ALTER LOGIN nilo_migrator WITH PASSWORD = '$(NILO_DB_MIGRATOR_PASSWORD)';
END
GO

IF NOT EXISTS (SELECT 1 FROM sys.sql_logins WHERE name = N'nilo_app')
BEGIN
    CREATE LOGIN nilo_app WITH PASSWORD = '$(NILO_DB_APP_PASSWORD)', CHECK_POLICY = ON;
END
ELSE
BEGIN
    ALTER LOGIN nilo_app WITH PASSWORD = '$(NILO_DB_APP_PASSWORD)';
END
GO

IF NOT EXISTS (SELECT 1 FROM sys.database_principals WHERE name = N'nilo_migrator')
BEGIN
    CREATE USER nilo_migrator FOR LOGIN nilo_migrator;
END

IF NOT EXISTS (SELECT 1 FROM sys.database_principals WHERE name = N'nilo_app')
BEGIN
    CREATE USER nilo_app FOR LOGIN nilo_app;
END
GO

IF NOT EXISTS (
    SELECT 1
    FROM sys.database_role_members AS drm
    JOIN sys.database_principals AS r ON drm.role_principal_id = r.principal_id
    JOIN sys.database_principals AS m ON drm.member_principal_id = m.principal_id
    WHERE r.name = N'db_owner' AND m.name = N'nilo_migrator'
)
BEGIN
    ALTER ROLE db_owner ADD MEMBER nilo_migrator;
END
GO

-- Runtime login: DML on the schema only. New tables created by future
-- migrations inherit schema-level grants automatically.
GRANT SELECT, INSERT, UPDATE, DELETE ON SCHEMA::dbo TO nilo_app;
GO
