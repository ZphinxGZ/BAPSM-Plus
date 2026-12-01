SET NOCOUNT ON;
SET XACT_ABORT ON;
IF DB_NAME() <> N'BAPStockDB' OR SCHEMA_NAME() <> N'dbo'
    THROW 50000, 'Unexpected database or default schema.', 1;
IF OBJECT_ID(N'dbo.__EFMigrationsHistory', N'U') IS NULL
    THROW 50001, 'Migration history is missing.', 1;
IF NOT EXISTS (SELECT 1 FROM dbo.__EFMigrationsHistory WHERE MigrationId = N'20260714093430_firstfix')
    THROW 50002, 'Expected baseline migration is missing.', 1;
IF EXISTS (SELECT 1 FROM dbo.__EFMigrationsHistory WHERE MigrationId IN (N'20260811110250_AddBillingTables', N'20260811112634_AddSaleBillStockDocumentLink'))
   OR EXISTS (SELECT 1 FROM sys.tables WHERE LOWER(name) IN (N'customers', N'salebills', N'salebilllines'))
    THROW 50003, 'Billing schema or migration history has changed since preflight.', 1;
IF OBJECT_ID(N'dbo.StockDocuments', N'U') IS NULL
    THROW 50004, 'Expected stock documents table is missing.', 1;
BEGIN TRANSACTION;
GO
BEGIN TRANSACTION;
IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20260811110250_AddBillingTables'
)
BEGIN
    CREATE TABLE [Customers] (
        [CustomerID] int NOT NULL IDENTITY,
        [CustomerCode] int NOT NULL,
        [Name] nvarchar(300) NOT NULL,
        [Address] nvarchar(500) NULL,
        [District] nvarchar(100) NULL,
        [Province] nvarchar(100) NULL,
        [Phone1] nvarchar(50) NULL,
        [Phone2] nvarchar(50) NULL,
        [SalesZone] nvarchar(50) NULL,
        [TaxId] nvarchar(50) NULL,
        [ShippingInfo] nvarchar(500) NULL,
        [CreditLimit] decimal(18,2) NOT NULL,
        [IsActive] bit NOT NULL CONSTRAINT [DF_Customers_IsActive] DEFAULT CAST(1 AS bit),
        [CreatedAt] datetime2 NOT NULL CONSTRAINT [DF_Customers_CreatedAt] DEFAULT ((sysdatetime())),
        [UpdatedAt] datetime2 NOT NULL CONSTRAINT [DF_Customers_UpdatedAt] DEFAULT ((sysdatetime())),
        CONSTRAINT [PK_Customers] PRIMARY KEY ([CustomerID])
    );
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20260811110250_AddBillingTables'
)
BEGIN
    CREATE TABLE [SaleBills] (
        [SaleBillID] int NOT NULL IDENTITY,
        [BillNo] nvarchar(30) NOT NULL,
        [BillDate] datetime2 NOT NULL,
        [CustomerID] int NOT NULL,
        [PaymentTermsDays] int NOT NULL CONSTRAINT [DF_SaleBills_PaymentTermsDays] DEFAULT 30,
        [DueDate] datetime2 NOT NULL,
        [CustomerName] nvarchar(300) NOT NULL,
        [CustomerAddress] nvarchar(500) NULL,
        [CustomerDistrict] nvarchar(100) NULL,
        [CustomerProvince] nvarchar(100) NULL,
        [CustomerPhone] nvarchar(50) NULL,
        [CustomerSalesZone] nvarchar(50) NULL,
        [CustomerShippingInfo] nvarchar(500) NULL,
        [Note] nvarchar(500) NULL,
        [CreatedAt] datetime2 NOT NULL CONSTRAINT [DF_SaleBills_CreatedAt] DEFAULT ((sysdatetime())),
        [CreatedBy] nvarchar(100) NULL,
        CONSTRAINT [PK_SaleBills] PRIMARY KEY ([SaleBillID]),
        CONSTRAINT [FK_SaleBills_Customers] FOREIGN KEY ([CustomerID]) REFERENCES [Customers] ([CustomerID]) ON DELETE NO ACTION
    );
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20260811110250_AddBillingTables'
)
BEGIN
    CREATE TABLE [SaleBillLines] (
        [SaleBillLineID] int NOT NULL IDENTITY,
        [SaleBillID] int NOT NULL,
        [Sku] nvarchar(50) NULL,
        [Description] nvarchar(300) NOT NULL,
        [Qty] decimal(18,2) NOT NULL,
        [Unit] nvarchar(20) NOT NULL CONSTRAINT [DF_SaleBillLines_Unit] DEFAULT N'คัน',
        [UnitPrice] decimal(18,2) NOT NULL,
        [DiscountPerUnit] decimal(18,2) NOT NULL,
        [SortOrder] int NOT NULL CONSTRAINT [DF_SaleBillLines_SortOrder] DEFAULT 0,
        CONSTRAINT [PK_SaleBillLines] PRIMARY KEY ([SaleBillLineID]),
        CONSTRAINT [FK_SaleBillLines_SaleBills] FOREIGN KEY ([SaleBillID]) REFERENCES [SaleBills] ([SaleBillID]) ON DELETE CASCADE
    );
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20260811110250_AddBillingTables'
)
BEGIN
    CREATE INDEX [IX_Customers_Name] ON [Customers] ([Name]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20260811110250_AddBillingTables'
)
BEGIN
    CREATE UNIQUE INDEX [UQ_Customers_Code] ON [Customers] ([CustomerCode]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20260811110250_AddBillingTables'
)
BEGIN
    CREATE INDEX [IX_SaleBillLines_SaleBillID] ON [SaleBillLines] ([SaleBillID]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20260811110250_AddBillingTables'
)
BEGIN
    CREATE INDEX [IX_SaleBills_BillDate] ON [SaleBills] ([BillDate]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20260811110250_AddBillingTables'
)
BEGIN
    CREATE INDEX [IX_SaleBills_CustomerID] ON [SaleBills] ([CustomerID]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20260811110250_AddBillingTables'
)
BEGIN
    CREATE UNIQUE INDEX [UQ_SaleBills_BillNo] ON [SaleBills] ([BillNo]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20260811110250_AddBillingTables'
)
BEGIN
    INSERT INTO [__EFMigrationsHistory] ([MigrationId], [ProductVersion])
    VALUES (N'20260811110250_AddBillingTables', N'10.0.9');
END;

COMMIT;
GO

BEGIN TRANSACTION;
IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20260811112634_AddSaleBillStockDocumentLink'
)
BEGIN
    ALTER TABLE [SaleBills] ADD [StockDocumentID] bigint NULL;
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20260811112634_AddSaleBillStockDocumentLink'
)
BEGIN
    EXEC(N'CREATE UNIQUE INDEX [UQ_SaleBills_StockDocumentID] ON [SaleBills] ([StockDocumentID]) WHERE [StockDocumentID] IS NOT NULL');
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20260811112634_AddSaleBillStockDocumentLink'
)
BEGIN
    ALTER TABLE [SaleBills] ADD CONSTRAINT [FK_SaleBills_StockDocuments] FOREIGN KEY ([StockDocumentID]) REFERENCES [StockDocuments] ([DocumentID]) ON DELETE SET NULL;
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20260811112634_AddSaleBillStockDocumentLink'
)
BEGIN
    INSERT INTO [__EFMigrationsHistory] ([MigrationId], [ProductVersion])
    VALUES (N'20260811112634_AddSaleBillStockDocumentLink', N'10.0.9');
END;

COMMIT;
GO


IF (SELECT COUNT(*) FROM dbo.__EFMigrationsHistory WHERE MigrationId IN (N'20260811110250_AddBillingTables', N'20260811112634_AddSaleBillStockDocumentLink')) <> 2
   OR OBJECT_ID(N'dbo.Customers', N'U') IS NULL
   OR OBJECT_ID(N'dbo.SaleBills', N'U') IS NULL
   OR OBJECT_ID(N'dbo.SaleBillLines', N'U') IS NULL
   OR COL_LENGTH(N'dbo.SaleBills', N'StockDocumentID') IS NULL
   OR OBJECT_ID(N'dbo.FK_SaleBills_StockDocuments', N'F') IS NULL
    THROW 50005, 'Billing migration verification failed.', 1;
SELECT COUNT_BIG(*) AS ActiveCustomers FROM dbo.Customers WHERE IsActive = 1;
COMMIT TRANSACTION;
SELECT MigrationId FROM dbo.__EFMigrationsHistory WHERE MigrationId IN (N'20260811110250_AddBillingTables', N'20260811112634_AddSaleBillStockDocumentLink') ORDER BY MigrationId;
GO
