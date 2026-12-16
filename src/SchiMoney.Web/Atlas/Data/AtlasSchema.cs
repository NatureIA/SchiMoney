using Microsoft.EntityFrameworkCore;

namespace Atlas.Data;
public static class AtlasSchema {
    // Criação aditiva e idempotente. Não exclui nem altera tabelas históricas.
    // SQL Server da hospedagem já pode ter dbo.Usuarios com credenciais scrypt.
    private static readonly string[] Scripts = [
        """IF OBJECT_ID(N'dbo.AtlasProfilePhotos',N'U') IS NULL CREATE TABLE dbo.AtlasProfilePhotos (UserId nvarchar(450) NOT NULL PRIMARY KEY, Image varbinary(max) NOT NULL, UpdatedAtUtc datetime2 NOT NULL);""",
        """IF OBJECT_ID(N'dbo.AtlasFinRevenueEntries', N'U') IS NULL CREATE TABLE dbo.AtlasFinRevenueEntries (Id bigint IDENTITY(1,1) PRIMARY KEY, UserId nvarchar(450) NOT NULL, RevenueItemName nvarchar(160) NOT NULL, Amount decimal(18,2) NOT NULL, PaymentMethod nvarchar(40) NOT NULL, [Date] date NOT NULL, ReferenceName nvarchar(160) NULL, Notes nvarchar(1000) NULL, RecurringSeriesId uniqueidentifier NULL, RecurringOccurrenceKey nvarchar(7) NULL, CreatedAt datetime2 NOT NULL);""",
        """IF OBJECT_ID(N'dbo.AtlasFinRevenueEntries',N'U') IS NOT NULL AND COL_LENGTH(N'dbo.AtlasFinRevenueEntries',N'Received') IS NULL ALTER TABLE dbo.AtlasFinRevenueEntries ADD Received bit NOT NULL CONSTRAINT DF_AtlasRevenue_Received DEFAULT 1;""",
        """IF OBJECT_ID(N'dbo.AtlasFinRevenueEntries',N'U') IS NOT NULL AND COL_LENGTH(N'dbo.AtlasFinRevenueEntries',N'ExpectedReceiptDate') IS NULL ALTER TABLE dbo.AtlasFinRevenueEntries ADD ExpectedReceiptDate date NULL;""",
        """IF OBJECT_ID(N'dbo.AtlasFinRevenueEntries',N'U') IS NOT NULL AND COL_LENGTH(N'dbo.AtlasFinRevenueEntries',N'ReceivedDate') IS NULL ALTER TABLE dbo.AtlasFinRevenueEntries ADD ReceivedDate date NULL;""",
        """IF OBJECT_ID(N'dbo.AtlasFinExpenseEntries', N'U') IS NULL CREATE TABLE dbo.AtlasFinExpenseEntries (Id bigint IDENTITY(1,1) PRIMARY KEY, UserId nvarchar(450) NOT NULL, Description nvarchar(250) NOT NULL, Category nvarchar(100) NOT NULL, ExpenseType nvarchar(40) NOT NULL, Amount decimal(18,2) NOT NULL, PaymentMethod nvarchar(40) NOT NULL, [Date] date NOT NULL, DueDate date NULL, Paid bit NOT NULL, InstallmentGroupId uniqueidentifier NULL, InstallmentNumber int NULL, InstallmentTotal int NULL, RecurringSeriesId uniqueidentifier NULL, RecurringOccurrenceKey nvarchar(7) NULL, Notes nvarchar(1000) NULL, CreatedAt datetime2 NOT NULL);""",
        """IF OBJECT_ID(N'dbo.AtlasFinRecurringRevenueSeries', N'U') IS NULL CREATE TABLE dbo.AtlasFinRecurringRevenueSeries (Id uniqueidentifier PRIMARY KEY, UserId nvarchar(450) NOT NULL, RevenueItemName nvarchar(160) NOT NULL, Amount decimal(18,2) NOT NULL, PaymentMethod nvarchar(40) NOT NULL, ReferenceName nvarchar(160) NULL, Notes nvarchar(1000) NULL, StartDate date NOT NULL, EndDate date NULL, Active bit NOT NULL, CreatedAt datetime2 NOT NULL, UpdatedAt datetime2 NOT NULL);""",
        """IF OBJECT_ID(N'dbo.AtlasFinRecurringRevenueSeries',N'U') IS NOT NULL AND COL_LENGTH(N'dbo.AtlasFinRecurringRevenueSeries',N'ReceiptDay') IS NULL ALTER TABLE dbo.AtlasFinRecurringRevenueSeries ADD ReceiptDay int NULL;""",
        """IF OBJECT_ID(N'dbo.AtlasFinRecurringRevenueSeries',N'U') IS NOT NULL AND COL_LENGTH(N'dbo.AtlasFinRecurringRevenueSeries',N'ReceiptMonthOffset') IS NULL ALTER TABLE dbo.AtlasFinRecurringRevenueSeries ADD ReceiptMonthOffset int NOT NULL CONSTRAINT DF_AtlasRevenue_ReceiptMonthOffset DEFAULT 0;""",
        """IF OBJECT_ID(N'dbo.AtlasFinRecurringRevenueSeries',N'U') IS NOT NULL AND COL_LENGTH(N'dbo.AtlasFinRecurringRevenueSeries',N'FutureReceived') IS NULL ALTER TABLE dbo.AtlasFinRecurringRevenueSeries ADD FutureReceived bit NOT NULL CONSTRAINT DF_AtlasRevenue_FutureReceived DEFAULT 1;""",
        """IF OBJECT_ID(N'dbo.AtlasFinRecurringExpenseSeries', N'U') IS NULL CREATE TABLE dbo.AtlasFinRecurringExpenseSeries (Id uniqueidentifier PRIMARY KEY, UserId nvarchar(450) NOT NULL, Description nvarchar(250) NOT NULL, Category nvarchar(100) NOT NULL, ExpenseType nvarchar(40) NOT NULL, Amount decimal(18,2) NOT NULL, PaymentMethod nvarchar(40) NOT NULL, StartDate date NOT NULL, EndDate date NULL, Active bit NOT NULL, Notes nvarchar(1000) NULL, CreatedAt datetime2 NOT NULL, UpdatedAt datetime2 NOT NULL);""",
        """IF OBJECT_ID(N'dbo.AtlasFinRevenueItems', N'U') IS NULL CREATE TABLE dbo.AtlasFinRevenueItems (Id int IDENTITY(1,1) PRIMARY KEY, UserId nvarchar(450) NOT NULL, Name nvarchar(160) NOT NULL, Price decimal(18,2) NOT NULL DEFAULT 0, Active bit NOT NULL DEFAULT 1, CreatedAt datetime2 NOT NULL);""",
        """IF OBJECT_ID(N'dbo.AtlasFinGoals', N'U') IS NULL CREATE TABLE dbo.AtlasFinGoals (Id int IDENTITY(1,1) PRIMARY KEY, UserId nvarchar(450) NOT NULL, Name nvarchar(160) NOT NULL, TargetAmount decimal(18,2) NOT NULL, CurrentAmount decimal(18,2) NOT NULL DEFAULT 0, Deadline date NULL);""",
        """IF OBJECT_ID(N'dbo.AtlasFinAuditLog', N'U') IS NULL CREATE TABLE dbo.AtlasFinAuditLog (Id bigint IDENTITY(1,1) PRIMARY KEY, UserId nvarchar(450) NOT NULL, Action nvarchar(25) NOT NULL, Entity nvarchar(60) NOT NULL, EntityId nvarchar(70) NOT NULL, Details nvarchar(max) NULL, CreatedAt datetime2 NOT NULL);""",
        """IF OBJECT_ID(N'dbo.AtlasFinSeriesRevisions', N'U') IS NULL CREATE TABLE dbo.AtlasFinSeriesRevisions (Id bigint IDENTITY(1,1) PRIMARY KEY, UserId nvarchar(450) NOT NULL, SeriesId uniqueidentifier NOT NULL, Kind nvarchar(10) NOT NULL, EffectiveMonth date NOT NULL, SnapshotJson nvarchar(max) NOT NULL, CreatedAt datetime2 NOT NULL);""",
        """IF OBJECT_ID(N'dbo.AtlasFinRecurringExpenseSeries',N'U') IS NOT NULL AND COL_LENGTH(N'dbo.AtlasFinRecurringExpenseSeries',N'DueDay') IS NULL ALTER TABLE dbo.AtlasFinRecurringExpenseSeries ADD DueDay int NULL;""",
        """IF OBJECT_ID(N'dbo.AtlasFinRecurringExpenseSeries',N'U') IS NOT NULL AND COL_LENGTH(N'dbo.AtlasFinRecurringExpenseSeries',N'DueMonthOffset') IS NULL ALTER TABLE dbo.AtlasFinRecurringExpenseSeries ADD DueMonthOffset int NOT NULL CONSTRAINT DF_AtlasExpenseSeries_DueMonthOffset DEFAULT 0;""",
        """IF OBJECT_ID(N'dbo.AtlasFinExpenseEntries',N'U') IS NOT NULL AND COL_LENGTH(N'dbo.AtlasFinExpenseEntries',N'DueDate') IS NULL ALTER TABLE dbo.AtlasFinExpenseEntries ADD DueDate date NULL;""",
        """IF OBJECT_ID(N'dbo.AtlasPushSubscriptions',N'U') IS NULL CREATE TABLE dbo.AtlasPushSubscriptions ( Id bigint IDENTITY(1,1) NOT NULL CONSTRAINT PK_AtlasPushSubscriptions PRIMARY KEY, UserId nvarchar(450) NOT NULL, EndpointHash varchar(64) NOT NULL, Endpoint nvarchar(2048) NOT NULL, P256dh nvarchar(512) NOT NULL, Auth nvarchar(256) NOT NULL, Active bit NOT NULL CONSTRAINT DF_AtlasPush_Active DEFAULT 1, CreatedAt datetime2 NOT NULL CONSTRAINT DF_AtlasPush_Created DEFAULT SYSUTCDATETIME(), LastNotifiedUtc datetime2 NULL, LastNotifiedDay date NULL );""",
        """IF OBJECT_ID(N'dbo.AtlasPushSubscriptions',N'U') IS NOT NULL AND COL_LENGTH(N'dbo.AtlasPushSubscriptions',N'LastNotifiedSlot') IS NULL ALTER TABLE dbo.AtlasPushSubscriptions ADD LastNotifiedSlot int NULL;""",
        """IF OBJECT_ID(N'dbo.AtlasPushSubscriptions',N'U') IS NOT NULL AND COL_LENGTH(N'dbo.AtlasPushSubscriptions',N'LastDisplayedUtc') IS NULL ALTER TABLE dbo.AtlasPushSubscriptions ADD LastDisplayedUtc datetime2 NULL;""",
        """IF NOT EXISTS(SELECT 1 FROM sys.indexes WHERE name='UX_AtlasPush_EndpointHash' AND object_id=OBJECT_ID('dbo.AtlasPushSubscriptions')) CREATE UNIQUE INDEX UX_AtlasPush_EndpointHash ON dbo.AtlasPushSubscriptions(EndpointHash);""",
        """IF NOT EXISTS(SELECT 1 FROM sys.indexes WHERE name='IX_AtlasPush_UserActive' AND object_id=OBJECT_ID('dbo.AtlasPushSubscriptions')) CREATE INDEX IX_AtlasPush_UserActive ON dbo.AtlasPushSubscriptions(UserId,Active);""",
        """IF NOT EXISTS(SELECT 1 FROM sys.indexes WHERE name='IX_AF_Revenue_UserDate' AND object_id=OBJECT_ID('dbo.AtlasFinRevenueEntries')) CREATE INDEX IX_AF_Revenue_UserDate ON dbo.AtlasFinRevenueEntries(UserId,[Date]);""",
        """IF NOT EXISTS(SELECT 1 FROM sys.indexes WHERE name='UX_AF_Revenue_Occurrence' AND object_id=OBJECT_ID('dbo.AtlasFinRevenueEntries')) CREATE UNIQUE INDEX UX_AF_Revenue_Occurrence ON dbo.AtlasFinRevenueEntries(RecurringSeriesId,RecurringOccurrenceKey) WHERE RecurringSeriesId IS NOT NULL;""",
        """IF NOT EXISTS(SELECT 1 FROM sys.indexes WHERE name='IX_AF_Expense_UserDate' AND object_id=OBJECT_ID('dbo.AtlasFinExpenseEntries')) CREATE INDEX IX_AF_Expense_UserDate ON dbo.AtlasFinExpenseEntries(UserId,[Date]);""",
        """IF NOT EXISTS(SELECT 1 FROM sys.indexes WHERE name='UX_AF_Expense_Occurrence' AND object_id=OBJECT_ID('dbo.AtlasFinExpenseEntries')) CREATE UNIQUE INDEX UX_AF_Expense_Occurrence ON dbo.AtlasFinExpenseEntries(RecurringSeriesId,RecurringOccurrenceKey) WHERE RecurringSeriesId IS NOT NULL;""",
        """IF NOT EXISTS(SELECT 1 FROM sys.indexes WHERE name='IX_AF_Expense_Installment' AND object_id=OBJECT_ID('dbo.AtlasFinExpenseEntries')) CREATE INDEX IX_AF_Expense_Installment ON dbo.AtlasFinExpenseEntries(InstallmentGroupId);""",
        """IF NOT EXISTS(SELECT 1 FROM sys.indexes WHERE name='IX_AF_RSeries_Owner' AND object_id=OBJECT_ID('dbo.AtlasFinRecurringRevenueSeries')) CREATE INDEX IX_AF_RSeries_Owner ON dbo.AtlasFinRecurringRevenueSeries(UserId,Active);""",
        """IF NOT EXISTS(SELECT 1 FROM sys.indexes WHERE name='IX_AF_ESeries_Owner' AND object_id=OBJECT_ID('dbo.AtlasFinRecurringExpenseSeries')) CREATE INDEX IX_AF_ESeries_Owner ON dbo.AtlasFinRecurringExpenseSeries(UserId,Active);""",
        """IF NOT EXISTS(SELECT 1 FROM sys.indexes WHERE name='UX_AF_Item_OwnerName' AND object_id=OBJECT_ID('dbo.AtlasFinRevenueItems')) CREATE UNIQUE INDEX UX_AF_Item_OwnerName ON dbo.AtlasFinRevenueItems(UserId,Name);""",
        """IF NOT EXISTS(SELECT 1 FROM sys.indexes WHERE name='IX_AF_Goal_OwnerDeadline' AND object_id=OBJECT_ID('dbo.AtlasFinGoals')) CREATE INDEX IX_AF_Goal_OwnerDeadline ON dbo.AtlasFinGoals(UserId,Deadline);""",
        """IF NOT EXISTS(SELECT 1 FROM sys.indexes WHERE name='IX_AF_Audit_UserDate' AND object_id=OBJECT_ID('dbo.AtlasFinAuditLog')) CREATE INDEX IX_AF_Audit_UserDate ON dbo.AtlasFinAuditLog(UserId,CreatedAt);""",
        """IF NOT EXISTS(SELECT 1 FROM sys.indexes WHERE name='UX_AF_SeriesRevision' AND object_id=OBJECT_ID('dbo.AtlasFinSeriesRevisions')) CREATE UNIQUE INDEX UX_AF_SeriesRevision ON dbo.AtlasFinSeriesRevisions(UserId,SeriesId,Kind,EffectiveMonth);""",
        // Notification center is additive: no financial tables or historical rows are rewritten.
        """IF OBJECT_ID(N'dbo.AtlasUserNotifications',N'U') IS NULL CREATE TABLE dbo.AtlasUserNotifications (Id bigint IDENTITY(1,1) NOT NULL CONSTRAINT PK_AtlasUserNotifications PRIMARY KEY, UserId nvarchar(450) NOT NULL, DedupeKey varchar(160) NOT NULL, Kind varchar(40) NOT NULL, Title nvarchar(180) NOT NULL, Body nvarchar(500) NOT NULL, Url nvarchar(350) NOT NULL, CreatedAtUtc datetime2 NOT NULL CONSTRAINT DF_AtlasNotif_Created DEFAULT SYSUTCDATETIME(), ReadAtUtc datetime2 NULL);""",
        """IF OBJECT_ID(N'dbo.AtlasNotificationPreferences',N'U') IS NULL CREATE TABLE dbo.AtlasNotificationPreferences (UserId nvarchar(450) NOT NULL CONSTRAINT PK_AtlasNotificationPreferences PRIMARY KEY, ExpenseOverdue bit NOT NULL CONSTRAINT DF_AtlasPref_Overdue DEFAULT 1, ExpenseToday bit NOT NULL CONSTRAINT DF_AtlasPref_Today DEFAULT 1, ExpenseUpcoming bit NOT NULL CONSTRAINT DF_AtlasPref_Upcoming DEFAULT 1, ExpenseUndated bit NOT NULL CONSTRAINT DF_AtlasPref_Undated DEFAULT 1, RevenuePending bit NOT NULL CONSTRAINT DF_AtlasPref_Revenue DEFAULT 1, PushEnabled bit NOT NULL CONSTRAINT DF_AtlasPref_Push DEFAULT 1);""",
        """IF NOT EXISTS(SELECT 1 FROM sys.indexes WHERE name='UX_AtlasNotif_UserDedupe' AND object_id=OBJECT_ID('dbo.AtlasUserNotifications')) CREATE UNIQUE INDEX UX_AtlasNotif_UserDedupe ON dbo.AtlasUserNotifications(UserId,DedupeKey);""",
        """IF NOT EXISTS(SELECT 1 FROM sys.indexes WHERE name='IX_AtlasNotif_UserCreated' AND object_id=OBJECT_ID('dbo.AtlasUserNotifications')) CREATE INDEX IX_AtlasNotif_UserCreated ON dbo.AtlasUserNotifications(UserId,CreatedAtUtc DESC);""",
        """IF OBJECT_ID(N'dbo.AtlasPushSubscriptions',N'U') IS NOT NULL AND COL_LENGTH(N'dbo.AtlasPushSubscriptions',N'LastAttemptUtc') IS NULL ALTER TABLE dbo.AtlasPushSubscriptions ADD LastAttemptUtc datetime2 NULL;""",
        """IF OBJECT_ID(N'dbo.AtlasPushSubscriptions',N'U') IS NOT NULL AND COL_LENGTH(N'dbo.AtlasPushSubscriptions',N'LastFailureUtc') IS NULL ALTER TABLE dbo.AtlasPushSubscriptions ADD LastFailureUtc datetime2 NULL;""",
        """IF OBJECT_ID(N'dbo.AtlasPushSubscriptions',N'U') IS NOT NULL AND COL_LENGTH(N'dbo.AtlasPushSubscriptions',N'LastFailureReason') IS NULL ALTER TABLE dbo.AtlasPushSubscriptions ADD LastFailureReason nvarchar(160) NULL;""",
        // Original reference metadata: separate nullable columns; existing posting/due dates remain untouched.
        """IF COL_LENGTH(N'dbo.AtlasFinExpenseEntries',N'OriginalReferenceDate') IS NULL ALTER TABLE dbo.AtlasFinExpenseEntries ADD OriginalReferenceDate date NULL;""",
        """IF COL_LENGTH(N'dbo.AtlasFinRecurringExpenseSeries',N'OriginalReferenceDate') IS NULL ALTER TABLE dbo.AtlasFinRecurringExpenseSeries ADD OriginalReferenceDate date NULL;""",
        // Recover only explicit CREATE audit dates linked by both owner and group/series GUID.
        // The two JSON casings correspond to the existing manual and Chat writers.
        // Missing, invalid or conflicting audit dates stay NULL; no inference from payment/creation dates.
        """
        ;WITH SourceDates AS (
            SELECT UserId, TRY_CONVERT(uniqueidentifier,EntityId) AS GroupId,
                   TRY_CONVERT(date,COALESCE(
                     JSON_VALUE(CASE WHEN ISJSON(Details)=1 THEN Details ELSE (NCHAR(123) + NCHAR(125)) END,'$.ReferenceDate'),
                     JSON_VALUE(CASE WHEN ISJSON(Details)=1 THEN Details ELSE (NCHAR(123) + NCHAR(125)) END,'$.referenceDate')
                   ),126) AS OriginalDate
            FROM dbo.AtlasFinAuditLog
            WHERE Action=N'CREATE' AND Entity=N'ExpenseInstallments' AND LEN(EntityId)=36
        ), Reliable AS (
            SELECT UserId,GroupId,MIN(OriginalDate) AS OriginalDate
            FROM SourceDates WHERE GroupId IS NOT NULL
            GROUP BY UserId,GroupId
            HAVING COUNT(*)=COUNT(OriginalDate) AND COUNT(DISTINCT OriginalDate)=1
               AND MIN(OriginalDate)>='20000101' AND MAX(OriginalDate)<='21001231'
        )
        UPDATE e SET OriginalReferenceDate=r.OriginalDate
        FROM dbo.AtlasFinExpenseEntries e INNER JOIN Reliable r
          ON r.UserId=e.UserId AND r.GroupId=e.InstallmentGroupId
        WHERE e.OriginalReferenceDate IS NULL;
        """,
        """
        ;WITH SourceDates AS (
            SELECT UserId, TRY_CONVERT(uniqueidentifier,EntityId) AS SeriesId,
                   TRY_CONVERT(date,COALESCE(
                     JSON_VALUE(CASE WHEN ISJSON(Details)=1 THEN Details ELSE (NCHAR(123) + NCHAR(125)) END,'$.ReferenceDate'),
                     JSON_VALUE(CASE WHEN ISJSON(Details)=1 THEN Details ELSE (NCHAR(123) + NCHAR(125)) END,'$.referenceDate')
                   ),126) AS OriginalDate
            FROM dbo.AtlasFinAuditLog
            WHERE Action=N'CREATE' AND Entity=N'RecurringExpenseSeries' AND LEN(EntityId)=36
        ), Reliable AS (
            SELECT UserId,SeriesId,MIN(OriginalDate) AS OriginalDate
            FROM SourceDates WHERE SeriesId IS NOT NULL
            GROUP BY UserId,SeriesId
            HAVING COUNT(*)=COUNT(OriginalDate) AND COUNT(DISTINCT OriginalDate)=1
               AND MIN(OriginalDate)>='20000101' AND MAX(OriginalDate)<='21001231'
        )
        UPDATE s SET OriginalReferenceDate=r.OriginalDate
        FROM dbo.AtlasFinRecurringExpenseSeries s INNER JOIN Reliable r
          ON r.UserId=s.UserId AND r.SeriesId=s.Id
        WHERE s.OriginalReferenceDate IS NULL;
        """,
        """
        UPDATE e SET OriginalReferenceDate=s.OriginalReferenceDate
        FROM dbo.AtlasFinExpenseEntries e INNER JOIN dbo.AtlasFinRecurringExpenseSeries s
          ON s.UserId=e.UserId AND s.Id=e.RecurringSeriesId
        WHERE e.OriginalReferenceDate IS NULL AND s.OriginalReferenceDate IS NOT NULL;
        """
    ];
    public static async Task EnsureAsync(FinanceDbContext db) {
        foreach (var command in Scripts) await db.Database.ExecuteSqlRawAsync(command);
    }
}