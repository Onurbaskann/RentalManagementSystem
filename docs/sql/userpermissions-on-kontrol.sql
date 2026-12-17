-- Paket 3 öncesinde Onur'un inceleyeceği salt okuma raporu.
-- Her satır bir doğrudan izin kaydıdır. Satır sayıları kullanıcı başına tekrarlanır.
-- Rol örtüşmesi mevcut UserRoleRepository.GetPermissionsAsync koşulunu izler.
-- Bin2 ve DATALENGTH karşılaştırması izin kodu yazımını ve sondaki boşlukları ayırır.
-- Rol örtüşmesi tek başına bir yetkilendirme kararı değildir.
SELECT
    directPermission.[UserId],
    COUNT_BIG(*) OVER (PARTITION BY directPermission.[UserId]) AS [DogrudanIzinSatirSayisi],
    COUNT_BIG(CASE WHEN directPermission.[IsDeleted] = 0 THEN 1 END)
        OVER (PARTITION BY directPermission.[UserId]) AS [SilinmemisDogrudanIzinSatirSayisi],
    directPermission.[Id] AS [DogrudanIzinId],
    directPermission.[Permission] AS [IzinKodu],
    directPermission.[Aktif] AS [IzinSatiriAktif],
    directPermission.[IsDeleted] AS [IzinSatiriSilinmis],
    CASE WHEN account.[Id] IS NULL THEN 0 ELSE 1 END AS [KullaniciBulundu],
    account.[IsActive] AS [KullaniciAktif],
    account.[IsDeleted] AS [KullaniciSilinmis],
    roleMatch.[IzinRoldenGeliyor],
    CASE WHEN roleMatch.[IzinRoldenGeliyor] = 0 THEN directPermission.[Permission] END
        AS [RolIzinleriyleOrtusmeyenKod]
FROM [dbo].[KullaniciYetkileri] AS directPermission
LEFT JOIN [dbo].[AspNetUsers] AS account ON account.[Id] = directPermission.[UserId]
CROSS APPLY (
    SELECT CASE WHEN EXISTS (
        SELECT 1
        FROM [dbo].[KullaniciRoller] AS membership
        INNER JOIN [dbo].[Roller] AS assignedRole ON assignedRole.[Id] = membership.[RolId]
        INNER JOIN [dbo].[RolYetkileri] AS rolePermission ON rolePermission.[RolId] = assignedRole.[Id]
        WHERE membership.[UserId] = directPermission.[UserId]
            AND membership.[IsDeleted] = 0
            AND assignedRole.[Aktif] = 1
            AND assignedRole.[IsDeleted] = 0
            AND rolePermission.[Permission] COLLATE Latin1_General_100_BIN2
                = directPermission.[Permission] COLLATE Latin1_General_100_BIN2
            AND DATALENGTH(rolePermission.[Permission]) = DATALENGTH(directPermission.[Permission])
    ) THEN 1 ELSE 0 END AS [IzinRoldenGeliyor]
) AS roleMatch
ORDER BY directPermission.[UserId], directPermission.[Permission], directPermission.[Id];
