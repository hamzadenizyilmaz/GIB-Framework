-- Uygulamanın günlük çalışmada kullandığı SQL hesabı için sınırlı rol.
-- Kurulum veya yükseltme betiğinden sonra, yetkili bir hesapla hedef veritabanında çalıştırın.
-- Betik yeniden çalıştırılabilir. Ardından hesabı role ekleyin ve db_owner rolünden çıkarın:
--   ALTER ROLE gibframework_app ADD MEMBER [uygulama_kullanicisi];
--   ALTER ROLE db_owner DROP MEMBER [uygulama_kullanicisi];

SET NOCOUNT ON;

IF OBJECT_ID(N'dbo.SchemaInfo', N'U') IS NULL
    THROW 51200, N'GIB Framework veritabanını seçin ve önce kurulum veya yükseltme betiğini çalıştırın.', 1;

IF DATABASE_PRINCIPAL_ID(N'gibframework_app') IS NULL
    CREATE ROLE gibframework_app;

GRANT SELECT, INSERT, UPDATE, DELETE, EXECUTE ON SCHEMA::dbo TO gibframework_app;
GRANT VIEW DEFINITION ON SCHEMA::dbo TO gibframework_app;

SELECT u.name AS Uye, r.name AS Rol
FROM sys.database_role_members m
JOIN sys.database_principals r ON r.principal_id = m.role_principal_id
JOIN sys.database_principals u ON u.principal_id = m.member_principal_id
WHERE r.name IN (N'gibframework_app', N'db_owner') AND u.name <> N'dbo'
ORDER BY u.name, r.name;
