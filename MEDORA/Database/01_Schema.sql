/* =====================================================================
   MEDORA - Bütünleşik Hastane ve Kurumsal Yönetim Sistemi
   01_Schema.sql : SQL Server şeması (tekrar çalıştırılabilir / idempotent)
   - Yalnızca hedef veritabanında (proje veritabanı: medoraDB) çalıştırılır.
   - Var olan tabloları DÜŞÜRMEZ, verileri SİLMEZ; eksik nesneleri ekler.
   - Zaman damgaları UTC (datetime2) saklanır, arayüzde yerel saate çevrilir.
   - Para alanları decimal(18,2).
   Kurulum aracı (MEDORA.Setup) bu dosyayı "GO" ayırıcılarına göre bölüp
   tek bir transaction içinde çalıştırır. SSMS'ten de çalıştırılabilir.
   ===================================================================== */
SET NOCOUNT ON;
SET QUOTED_IDENTIFIER ON;
SET ANSI_NULLS ON;
SET ANSI_PADDING ON;
SET ANSI_WARNINGS ON;
SET ARITHABORT ON;
SET CONCAT_NULL_YIELDS_NULL ON;
SET XACT_ABORT ON;
GO

/* ---------- Teknik / sistem ---------- */
IF OBJECT_ID(N'dbo.SchemaInfo','U') IS NULL
CREATE TABLE dbo.SchemaInfo(
    Id int NOT NULL CONSTRAINT PK_SchemaInfo PRIMARY KEY,
    SchemaVersion int NOT NULL,
    DataMode nvarchar(20) NOT NULL CONSTRAINT CK_SchemaInfo_Mode CHECK (DataMode IN (N'Empty',N'Training')),
    InstalledAt datetime2(0) NOT NULL CONSTRAINT DF_SchemaInfo_At DEFAULT SYSUTCDATETIME(),
    SeedCompletedAt datetime2(0) NULL);
GO
IF OBJECT_ID(N'dbo.Settings','U') IS NULL
CREATE TABLE dbo.Settings(
    [Key] nvarchar(100) NOT NULL CONSTRAINT PK_Settings PRIMARY KEY,
    [Value] nvarchar(max) NULL,
    UpdatedAt datetime2(0) NOT NULL CONSTRAINT DF_Settings_At DEFAULT SYSUTCDATETIME(),
    UpdatedBy int NULL);
GO
IF OBJECT_ID(N'dbo.Modules','U') IS NULL
CREATE TABLE dbo.Modules(
    Code nvarchar(40) NOT NULL CONSTRAINT PK_Modules PRIMARY KEY,
    NameTr nvarchar(100) NOT NULL, NameEn nvarchar(100) NOT NULL,
    GroupCode nvarchar(40) NOT NULL,
    SortOrder int NOT NULL CONSTRAINT DF_Modules_Sort DEFAULT 0,
    IsEnabled bit NOT NULL CONSTRAINT DF_Modules_En DEFAULT 1,
    IsCore bit NOT NULL CONSTRAINT DF_Modules_Core DEFAULT 0);
GO

/* ---------- Organizasyon (AD benzeri bağımsız yerel dizin) ---------- */
IF OBJECT_ID(N'dbo.OrgUnits','U') IS NULL
CREATE TABLE dbo.OrgUnits(
    Id int IDENTITY(1,1) NOT NULL CONSTRAINT PK_OrgUnits PRIMARY KEY,
    ParentId int NULL CONSTRAINT FK_OrgUnits_Parent REFERENCES dbo.OrgUnits(Id),
    Code nvarchar(40) NOT NULL CONSTRAINT UQ_OrgUnits_Code UNIQUE,
    NameTr nvarchar(150) NOT NULL, NameEn nvarchar(150) NOT NULL,
    UnitType nvarchar(20) NOT NULL CONSTRAINT CK_OrgUnits_Type CHECK (UnitType IN (N'Root',N'Folder',N'Clinical',N'Service',N'Administrative')),
    Email nvarchar(150) NULL,
    ManagerStaffId int NULL,
    IsActive bit NOT NULL CONSTRAINT DF_OrgUnits_Active DEFAULT 1,
    SortOrder int NOT NULL CONSTRAINT DF_OrgUnits_Sort DEFAULT 0,
    RowVer rowversion NOT NULL);
GO
IF OBJECT_ID(N'dbo.Specialties','U') IS NULL
CREATE TABLE dbo.Specialties(
    Id int IDENTITY(1,1) NOT NULL CONSTRAINT PK_Specialties PRIMARY KEY,
    Code nvarchar(20) NOT NULL CONSTRAINT UQ_Specialties_Code UNIQUE,
    NameTr nvarchar(150) NOT NULL, NameEn nvarchar(150) NOT NULL,
    OrgUnitId int NOT NULL CONSTRAINT FK_Specialties_Org REFERENCES dbo.OrgUnits(Id),
    ExamFee decimal(18,2) NOT NULL CONSTRAINT DF_Spec_Fee DEFAULT 0 CONSTRAINT CK_Spec_Fee CHECK (ExamFee >= 0),
    SlotMinutes int NOT NULL CONSTRAINT DF_Spec_Slot DEFAULT 15 CONSTRAINT CK_Spec_Slot CHECK (SlotMinutes BETWEEN 5 AND 120),
    TemplateCode nvarchar(30) NOT NULL CONSTRAINT DF_Spec_Tpl DEFAULT N'GENERAL',
    DescriptionTr nvarchar(1000) NULL, DescriptionEn nvarchar(1000) NULL,
    ImagePath nvarchar(260) NULL,
    IconKey nvarchar(30) NULL,
    WebVisible bit NOT NULL CONSTRAINT DF_Spec_Web DEFAULT 1,
    IsActive bit NOT NULL CONSTRAINT DF_Spec_Active DEFAULT 1,
    SortOrder int NOT NULL CONSTRAINT DF_Spec_Sort DEFAULT 0,
    RowVer rowversion NOT NULL);
GO
IF OBJECT_ID(N'dbo.Roles','U') IS NULL
CREATE TABLE dbo.Roles(
    Id int IDENTITY(1,1) NOT NULL CONSTRAINT PK_Roles PRIMARY KEY,
    Code nvarchar(40) NOT NULL CONSTRAINT UQ_Roles_Code UNIQUE,
    NameTr nvarchar(100) NOT NULL, NameEn nvarchar(100) NOT NULL,
    IsSuperAdmin bit NOT NULL CONSTRAINT DF_Roles_SA DEFAULT 0,
    IsPatient bit NOT NULL CONSTRAINT DF_Roles_Pat DEFAULT 0,
    CeilingLevel int NOT NULL CONSTRAINT DF_Roles_Ceil DEFAULT 1,
    StartModule nvarchar(40) NOT NULL CONSTRAINT DF_Roles_Start DEFAULT N'dashboard',
    StaffType nvarchar(30) NULL);
GO
IF OBJECT_ID(N'dbo.Permissions','U') IS NULL
CREATE TABLE dbo.Permissions(
    Code nvarchar(60) NOT NULL CONSTRAINT PK_Permissions PRIMARY KEY,
    ModuleCode nvarchar(40) NOT NULL,
    ActionCode nvarchar(20) NOT NULL,
    NameTr nvarchar(150) NOT NULL, NameEn nvarchar(150) NOT NULL,
    Sensitivity int NOT NULL CONSTRAINT DF_Perm_Sens DEFAULT 1);
GO
IF OBJECT_ID(N'dbo.RolePermissions','U') IS NULL
CREATE TABLE dbo.RolePermissions(
    RoleId int NOT NULL CONSTRAINT FK_RP_Role REFERENCES dbo.Roles(Id),
    PermissionCode nvarchar(60) NOT NULL CONSTRAINT FK_RP_Perm REFERENCES dbo.Permissions(Code),
    CONSTRAINT PK_RolePermissions PRIMARY KEY (RoleId, PermissionCode));
GO
IF OBJECT_ID(N'dbo.Staff','U') IS NULL
CREATE TABLE dbo.Staff(
    Id int IDENTITY(1,1) NOT NULL CONSTRAINT PK_Staff PRIMARY KEY,
    SicilNo nvarchar(20) NOT NULL CONSTRAINT UQ_Staff_Sicil UNIQUE,
    FirstName nvarchar(60) NOT NULL, LastName nvarchar(60) NOT NULL,
    TitleTr nvarchar(60) NULL, TitleEn nvarchar(60) NULL,
    AcademicTitle nvarchar(30) NULL,
    StaffType nvarchar(30) NOT NULL CONSTRAINT CK_Staff_Type CHECK (StaffType IN (N'Doctor',N'Nurse',N'Technician',N'Pharmacist',N'Administrative',N'Support',N'IT',N'Executive')),
    OrgUnitId int NOT NULL CONSTRAINT FK_Staff_Org REFERENCES dbo.OrgUnits(Id),
    SpecialtyId int NULL CONSTRAINT FK_Staff_Spec REFERENCES dbo.Specialties(Id),
    ManagerStaffId int NULL CONSTRAINT FK_Staff_Mgr REFERENCES dbo.Staff(Id),
    Gender char(1) NULL CONSTRAINT CK_Staff_Gender CHECK (Gender IN ('F','M')),
    Phone nvarchar(30) NULL, PhoneExt nvarchar(10) NULL,
    HireDate date NOT NULL,
    LeaveDate date NULL,
    Status nvarchar(20) NOT NULL CONSTRAINT DF_Staff_Status DEFAULT N'Active' CONSTRAINT CK_Staff_Status CHECK (Status IN (N'Active',N'OnLeave',N'Left',N'Pending')),
    AnnualLeaveDays int NOT NULL CONSTRAINT DF_Staff_Leave DEFAULT 14 CONSTRAINT CK_Staff_Leave CHECK (AnnualLeaveDays BETWEEN 0 AND 60),
    PhotoPath nvarchar(260) NULL,
    BioTr nvarchar(2000) NULL, BioEn nvarchar(2000) NULL,
    WebVisible bit NOT NULL CONSTRAINT DF_Staff_Web DEFAULT 0,
    CreatedAt datetime2(0) NOT NULL CONSTRAINT DF_Staff_Created DEFAULT SYSUTCDATETIME(),
    RowVer rowversion NOT NULL);
GO
IF NOT EXISTS (SELECT 1 FROM sys.foreign_keys WHERE name = N'FK_OrgUnits_Manager')
    ALTER TABLE dbo.OrgUnits ADD CONSTRAINT FK_OrgUnits_Manager FOREIGN KEY (ManagerStaffId) REFERENCES dbo.Staff(Id);
GO
IF OBJECT_ID(N'dbo.Patients','U') IS NULL
CREATE TABLE dbo.Patients(
    Id int IDENTITY(1,1) NOT NULL CONSTRAINT PK_Patients PRIMARY KEY,
    PatientNo nvarchar(20) NOT NULL CONSTRAINT UQ_Patients_No UNIQUE,
    FirstName nvarchar(60) NOT NULL, LastName nvarchar(60) NOT NULL,
    BirthDate date NOT NULL CONSTRAINT CK_Patients_Birth CHECK (BirthDate >= '1900-01-01'),
    Gender char(1) NOT NULL CONSTRAINT CK_Patients_Gender CHECK (Gender IN ('F','M')),
    IdType nvarchar(20) NOT NULL CONSTRAINT DF_Patients_IdType DEFAULT N'National' CONSTRAINT CK_Patients_IdType CHECK (IdType IN (N'National',N'Passport',N'Foreign',N'None')),
    IdNumberEnc varbinary(512) NULL,
    IdNumberHash varbinary(32) NULL,
    Phone nvarchar(30) NULL,
    Email nvarchar(150) NULL,
    City nvarchar(60) NULL,
    Address nvarchar(300) NULL,
    BloodType nvarchar(5) NULL,
    InstitutionId int NULL,
    EmergencyContact nvarchar(150) NULL,
    IsActive bit NOT NULL CONSTRAINT DF_Patients_Active DEFAULT 1,
    CreatedAt datetime2(0) NOT NULL CONSTRAINT DF_Patients_Created DEFAULT SYSUTCDATETIME(),
    CreatedBy int NULL,
    RowVer rowversion NOT NULL,
    INDEX IX_Patients_Name (LastName, FirstName),
    INDEX IX_Patients_Birth (BirthDate));
GO
IF OBJECT_ID(N'dbo.Users','U') IS NULL
CREATE TABLE dbo.Users(
    Id int IDENTITY(1,1) NOT NULL CONSTRAINT PK_Users PRIMARY KEY,
    UserType nvarchar(10) NOT NULL CONSTRAINT CK_Users_Type CHECK (UserType IN (N'Staff',N'Patient')), -- yeni kayıtlar yalnız personel (Patient yalnız eski sürüm verisi içindir)
    Username nvarchar(60) NULL,
    Email nvarchar(150) NOT NULL,
    PasswordHash varbinary(64) NOT NULL,
    PasswordSalt varbinary(32) NOT NULL,
    PasswordIterations int NOT NULL CONSTRAINT CK_Users_Iter CHECK (PasswordIterations BETWEEN 10000 AND 5000000),
    PasswordAlgorithm nvarchar(30) NOT NULL CONSTRAINT DF_Users_Alg DEFAULT N'PBKDF2-SHA256',
    PasswordChangedAt datetime2(0) NULL,
    RoleId int NOT NULL CONSTRAINT FK_Users_Role REFERENCES dbo.Roles(Id),
    StaffId int NULL CONSTRAINT FK_Users_Staff REFERENCES dbo.Staff(Id),
    PatientId int NULL CONSTRAINT FK_Users_Patient REFERENCES dbo.Patients(Id),
    IsSuperAdmin bit NOT NULL CONSTRAINT DF_Users_SA DEFAULT 0,
    IsActive bit NOT NULL CONSTRAINT DF_Users_Active DEFAULT 1,
    MustChangePassword bit NOT NULL CONSTRAINT DF_Users_MCP DEFAULT 1,
    FailedLoginCount int NOT NULL CONSTRAINT DF_Users_Failed DEFAULT 0,
    LockoutUntil datetime2(0) NULL,
    ExpiresAt datetime2(0) NULL,
    LastLoginAt datetime2(0) NULL,
    Language char(2) NOT NULL CONSTRAINT DF_Users_Lang DEFAULT 'tr' CONSTRAINT CK_Users_Lang CHECK (Language IN ('tr','en')),
    Theme nvarchar(10) NOT NULL CONSTRAINT DF_Users_Theme DEFAULT N'light' CONSTRAINT CK_Users_Theme CHECK (Theme IN (N'light',N'dark')),
    QuickAccess nvarchar(400) NULL,
    CreatedAt datetime2(0) NOT NULL CONSTRAINT DF_Users_Created DEFAULT SYSUTCDATETIME(),
    CreatedBy int NULL,
    DeactivatedAt datetime2(0) NULL,
    RowVer rowversion NOT NULL,
    CONSTRAINT CK_Users_Link CHECK ((UserType = N'Staff' AND StaffId IS NOT NULL AND PatientId IS NULL AND Username IS NOT NULL)
                                  OR (UserType = N'Patient' AND PatientId IS NOT NULL AND StaffId IS NULL AND Username IS NULL AND IsSuperAdmin = 0)));
GO
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'UX_Users_Username')
    CREATE UNIQUE INDEX UX_Users_Username ON dbo.Users(Username) WHERE Username IS NOT NULL;
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'UX_Users_Email')
    CREATE UNIQUE INDEX UX_Users_Email ON dbo.Users(Email);
-- Tek Super Admin invariantı: aynı anda yalnızca bir IsSuperAdmin=1 satırı olabilir.
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'UX_Users_SingleSuperAdmin')
    CREATE UNIQUE INDEX UX_Users_SingleSuperAdmin ON dbo.Users(IsSuperAdmin) WHERE IsSuperAdmin = 1;
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'UX_Users_Staff')
    CREATE UNIQUE INDEX UX_Users_Staff ON dbo.Users(StaffId) WHERE StaffId IS NOT NULL;
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'UX_Users_Patient')
    CREATE UNIQUE INDEX UX_Users_Patient ON dbo.Users(PatientId) WHERE PatientId IS NOT NULL;
GO
IF OBJECT_ID(N'dbo.SecurityGroups','U') IS NULL
CREATE TABLE dbo.SecurityGroups(
    Id int IDENTITY(1,1) NOT NULL CONSTRAINT PK_SecurityGroups PRIMARY KEY,
    Name nvarchar(60) NOT NULL CONSTRAINT UQ_SecurityGroups_Name UNIQUE,
    DescriptionTr nvarchar(300) NULL, DescriptionEn nvarchar(300) NULL,
    IsActive bit NOT NULL CONSTRAINT DF_SG_Active DEFAULT 1);
GO
IF OBJECT_ID(N'dbo.GroupPermissions','U') IS NULL
CREATE TABLE dbo.GroupPermissions(
    GroupId int NOT NULL CONSTRAINT FK_GP_Group REFERENCES dbo.SecurityGroups(Id),
    PermissionCode nvarchar(60) NOT NULL CONSTRAINT FK_GP_Perm REFERENCES dbo.Permissions(Code),
    CONSTRAINT PK_GroupPermissions PRIMARY KEY (GroupId, PermissionCode));
GO
IF OBJECT_ID(N'dbo.GroupMembers','U') IS NULL
CREATE TABLE dbo.GroupMembers(
    GroupId int NOT NULL CONSTRAINT FK_GM_Group REFERENCES dbo.SecurityGroups(Id),
    UserId int NOT NULL CONSTRAINT FK_GM_User REFERENCES dbo.Users(Id),
    AddedAt datetime2(0) NOT NULL CONSTRAINT DF_GM_At DEFAULT SYSUTCDATETIME(),
    AddedBy int NULL,
    CONSTRAINT PK_GroupMembers PRIMARY KEY (GroupId, UserId));
GO
IF OBJECT_ID(N'dbo.TemporaryGrants','U') IS NULL
CREATE TABLE dbo.TemporaryGrants(
    Id int IDENTITY(1,1) NOT NULL CONSTRAINT PK_TemporaryGrants PRIMARY KEY,
    UserId int NOT NULL CONSTRAINT FK_TG_User REFERENCES dbo.Users(Id),
    PermissionCode nvarchar(60) NOT NULL CONSTRAINT FK_TG_Perm REFERENCES dbo.Permissions(Code),
    StartsAt datetime2(0) NOT NULL, EndsAt datetime2(0) NOT NULL,
    Reason nvarchar(300) NOT NULL,
    GrantedBy int NOT NULL CONSTRAINT FK_TG_By REFERENCES dbo.Users(Id),
    GrantedAt datetime2(0) NOT NULL CONSTRAINT DF_TG_At DEFAULT SYSUTCDATETIME(),
    IsDelegation bit NOT NULL CONSTRAINT DF_TG_Del DEFAULT 0,
    RevokedAt datetime2(0) NULL, RevokedBy int NULL,
    CONSTRAINT CK_TG_Range CHECK (EndsAt > StartsAt));
GO
IF OBJECT_ID(N'dbo.PermissionRequests','U') IS NULL
CREATE TABLE dbo.PermissionRequests(
    Id int IDENTITY(1,1) NOT NULL CONSTRAINT PK_PermissionRequests PRIMARY KEY,
    UserId int NOT NULL CONSTRAINT FK_PR_User REFERENCES dbo.Users(Id),
    PermissionCode nvarchar(60) NOT NULL CONSTRAINT FK_PR_Perm REFERENCES dbo.Permissions(Code),
    Reason nvarchar(300) NOT NULL,
    DurationDays int NOT NULL CONSTRAINT CK_PR_Days CHECK (DurationDays BETWEEN 1 AND 90),
    Status nvarchar(20) NOT NULL CONSTRAINT DF_PR_Status DEFAULT N'Pending' CONSTRAINT CK_PR_Status CHECK (Status IN (N'Pending',N'Approved',N'Rejected',N'Cancelled')),
    RequestedAt datetime2(0) NOT NULL CONSTRAINT DF_PR_At DEFAULT SYSUTCDATETIME(),
    DecidedBy int NULL CONSTRAINT FK_PR_DecBy REFERENCES dbo.Users(Id),
    DecidedAt datetime2(0) NULL, DecisionNote nvarchar(300) NULL,
    GrantId int NULL CONSTRAINT FK_PR_Grant REFERENCES dbo.TemporaryGrants(Id));
GO
IF OBJECT_ID(N'dbo.AccountTemplates','U') IS NULL
CREATE TABLE dbo.AccountTemplates(
    Id int IDENTITY(1,1) NOT NULL CONSTRAINT PK_AccountTemplates PRIMARY KEY,
    NameTr nvarchar(100) NOT NULL, NameEn nvarchar(100) NOT NULL,
    RoleId int NOT NULL CONSTRAINT FK_AT_Role REFERENCES dbo.Roles(Id),
    StaffType nvarchar(30) NOT NULL,
    OrgUnitId int NULL CONSTRAINT FK_AT_Org REFERENCES dbo.OrgUnits(Id),
    GroupNames nvarchar(300) NULL,
    IsActive bit NOT NULL CONSTRAINT DF_AT_Active DEFAULT 1);
GO
IF OBJECT_ID(N'dbo.Sessions','U') IS NULL
CREATE TABLE dbo.Sessions(
    Id uniqueidentifier NOT NULL CONSTRAINT PK_Sessions PRIMARY KEY,
    UserId int NOT NULL CONSTRAINT FK_Sessions_User REFERENCES dbo.Users(Id),
    Client nvarchar(10) NOT NULL CONSTRAINT CK_Sessions_Client CHECK (Client IN (N'Desktop',N'Web',N'Test')),
    MachineName nvarchar(100) NULL,
    IpAddress nvarchar(64) NULL,
    UserAgent nvarchar(300) NULL,
    CreatedAt datetime2(0) NOT NULL CONSTRAINT DF_Sessions_At DEFAULT SYSUTCDATETIME(),
    LastSeenAt datetime2(0) NOT NULL CONSTRAINT DF_Sessions_Seen DEFAULT SYSUTCDATETIME(),
    EndedAt datetime2(0) NULL,
    EndReason nvarchar(40) NULL,
    INDEX IX_Sessions_User (UserId, CreatedAt DESC));
GO
IF OBJECT_ID(N'dbo.RecoveryCodes','U') IS NULL
CREATE TABLE dbo.RecoveryCodes(
    Id int IDENTITY(1,1) NOT NULL CONSTRAINT PK_RecoveryCodes PRIMARY KEY,
    UserId int NOT NULL CONSTRAINT FK_RC_User REFERENCES dbo.Users(Id),
    CodeHash varbinary(32) NOT NULL,
    CreatedAt datetime2(0) NOT NULL CONSTRAINT DF_RC_At DEFAULT SYSUTCDATETIME(),
    ExpiresAt datetime2(0) NOT NULL,
    IssuedBy int NOT NULL CONSTRAINT FK_RC_By REFERENCES dbo.Users(Id),
    UsedAt datetime2(0) NULL,
    FailedAttempts int NOT NULL CONSTRAINT DF_RC_Fail DEFAULT 0);
GO
IF OBJECT_ID(N'dbo.PasswordHistory','U') IS NULL
CREATE TABLE dbo.PasswordHistory(
    Id int IDENTITY(1,1) NOT NULL CONSTRAINT PK_PasswordHistory PRIMARY KEY,
    UserId int NOT NULL CONSTRAINT FK_PH_User REFERENCES dbo.Users(Id),
    PasswordHash varbinary(64) NOT NULL, PasswordSalt varbinary(32) NOT NULL, PasswordIterations int NOT NULL,
    ChangedAt datetime2(0) NOT NULL CONSTRAINT DF_PH_At DEFAULT SYSUTCDATETIME());
GO
IF OBJECT_ID(N'dbo.AuditLog','U') IS NULL
CREATE TABLE dbo.AuditLog(
    Id bigint IDENTITY(1,1) NOT NULL CONSTRAINT PK_AuditLog PRIMARY KEY,
    At datetime2(3) NOT NULL CONSTRAINT DF_Audit_At DEFAULT SYSUTCDATETIME(),
    UserId int NULL, Username nvarchar(150) NULL, RoleCode nvarchar(40) NULL,
    Action nvarchar(60) NOT NULL,
    EntityType nvarchar(60) NULL, EntityId nvarchar(60) NULL,
    Result nvarchar(20) NOT NULL CONSTRAINT CK_Audit_Result CHECK (Result IN (N'Success',N'Denied',N'Failed')),
    Detail nvarchar(1000) NULL,
    Client nvarchar(10) NULL, MachineName nvarchar(100) NULL, IpAddress nvarchar(64) NULL,
    SessionId uniqueidentifier NULL,
    IsSample bit NOT NULL CONSTRAINT DF_Audit_Sample DEFAULT 0,
    INDEX IX_Audit_At (At DESC),
    INDEX IX_Audit_User (UserId, At DESC));
GO
IF OBJECT_ID(N'dbo.ErrorLog','U') IS NULL
CREATE TABLE dbo.ErrorLog(
    Id bigint IDENTITY(1,1) NOT NULL CONSTRAINT PK_ErrorLog PRIMARY KEY,
    At datetime2(3) NOT NULL CONSTRAINT DF_Err_At DEFAULT SYSUTCDATETIME(),
    Source nvarchar(60) NOT NULL, Message nvarchar(1000) NOT NULL, Detail nvarchar(max) NULL, UserId int NULL);
GO
IF OBJECT_ID(N'dbo.Notifications','U') IS NULL
CREATE TABLE dbo.Notifications(
    Id bigint IDENTITY(1,1) NOT NULL CONSTRAINT PK_Notifications PRIMARY KEY,
    UserId int NOT NULL CONSTRAINT FK_Notif_User REFERENCES dbo.Users(Id),
    Kind nvarchar(30) NOT NULL,
    TitleTr nvarchar(200) NOT NULL, TitleEn nvarchar(200) NOT NULL,
    BodyTr nvarchar(1000) NULL, BodyEn nvarchar(1000) NULL,
    RefType nvarchar(40) NULL, RefId int NULL,
    DedupKey nvarchar(100) NULL,
    CreatedAt datetime2(0) NOT NULL CONSTRAINT DF_Notif_At DEFAULT SYSUTCDATETIME(),
    ReadAt datetime2(0) NULL,
    INDEX IX_Notif_User (UserId, ReadAt, CreatedAt DESC));
GO
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'UX_Notif_Dedup')
    CREATE UNIQUE INDEX UX_Notif_Dedup ON dbo.Notifications(UserId, DedupKey) WHERE DedupKey IS NOT NULL;
GO

/* ---------- Dosya deposu (şifreli, web root dışında) ---------- */
IF OBJECT_ID(N'dbo.StoredFiles','U') IS NULL
CREATE TABLE dbo.StoredFiles(
    Id uniqueidentifier NOT NULL CONSTRAINT PK_StoredFiles PRIMARY KEY,
    Category nvarchar(30) NOT NULL CONSTRAINT CK_SF_Cat CHECK (Category IN (N'PatientDocument',N'StaffDocument',N'Radiology',N'RadiologyPreview',N'WebImage',N'TicketAttachment',N'Contract',N'Logo')),
    OriginalName nvarchar(200) NOT NULL,
    ContentType nvarchar(100) NOT NULL,
    SizeBytes bigint NOT NULL CONSTRAINT CK_SF_Size CHECK (SizeBytes > 0),
    Sha256 varbinary(32) NOT NULL,
    IsEncrypted bit NOT NULL,
    KeyId nvarchar(40) NULL,
    UploadedBy int NULL,
    UploadedAt datetime2(0) NOT NULL CONSTRAINT DF_SF_At DEFAULT SYSUTCDATETIME(),
    IsDeleted bit NOT NULL CONSTRAINT DF_SF_Del DEFAULT 0);
GO

/* ---------- Kurumlar (anlaşmalı kurum / sigorta) ---------- */
IF OBJECT_ID(N'dbo.Institutions','U') IS NULL
CREATE TABLE dbo.Institutions(
    Id int IDENTITY(1,1) NOT NULL CONSTRAINT PK_Institutions PRIMARY KEY,
    Name nvarchar(150) NOT NULL CONSTRAINT UQ_Institutions_Name UNIQUE,
    InstitutionType nvarchar(30) NOT NULL CONSTRAINT CK_Inst_Type CHECK (InstitutionType IN (N'PrivateInsurance',N'Corporate',N'Foundation',N'Public')),
    CoveragePercent decimal(5,2) NOT NULL CONSTRAINT CK_Inst_Cov CHECK (CoveragePercent BETWEEN 0 AND 100),
    ContactName nvarchar(100) NULL, Phone nvarchar(30) NULL, Email nvarchar(150) NULL,
    DescriptionTr nvarchar(1000) NULL, DescriptionEn nvarchar(1000) NULL,
    ContractStart date NULL, ContractEnd date NULL,
    WebVisible bit NOT NULL CONSTRAINT DF_Inst_Web DEFAULT 1,
    IsActive bit NOT NULL CONSTRAINT DF_Inst_Active DEFAULT 1);
GO
IF NOT EXISTS (SELECT 1 FROM sys.foreign_keys WHERE name = N'FK_Patients_Inst')
    ALTER TABLE dbo.Patients ADD CONSTRAINT FK_Patients_Inst FOREIGN KEY (InstitutionId) REFERENCES dbo.Institutions(Id);
GO

/* ---------- Hasta dosyası ---------- */
IF OBJECT_ID(N'dbo.PatientAllergies','U') IS NULL
CREATE TABLE dbo.PatientAllergies(
    Id int IDENTITY(1,1) NOT NULL CONSTRAINT PK_PatientAllergies PRIMARY KEY,
    PatientId int NOT NULL CONSTRAINT FK_PA_Patient REFERENCES dbo.Patients(Id),
    Allergen nvarchar(100) NOT NULL,
    Reaction nvarchar(200) NULL,
    Severity nvarchar(10) NOT NULL CONSTRAINT CK_PA_Sev CHECK (Severity IN (N'Mild',N'Moderate',N'Severe')),
    RecordedBy int NULL, RecordedAt datetime2(0) NOT NULL CONSTRAINT DF_PA_At DEFAULT SYSUTCDATETIME());
GO
IF OBJECT_ID(N'dbo.PatientHistory','U') IS NULL
CREATE TABLE dbo.PatientHistory(
    Id int IDENTITY(1,1) NOT NULL CONSTRAINT PK_PatientHistory PRIMARY KEY,
    PatientId int NOT NULL CONSTRAINT FK_PHx_Patient REFERENCES dbo.Patients(Id),
    HistoryType nvarchar(20) NOT NULL CONSTRAINT CK_PHx_Type CHECK (HistoryType IN (N'Chronic',N'Medical',N'Surgical',N'Family',N'Medication',N'Habit')),
    Description nvarchar(300) NOT NULL,
    SinceDate date NULL,
    IsActive bit NOT NULL CONSTRAINT DF_PHx_Active DEFAULT 1,
    RecordedBy int NULL, RecordedAt datetime2(0) NOT NULL CONSTRAINT DF_PHx_At DEFAULT SYSUTCDATETIME());
GO
IF OBJECT_ID(N'dbo.PatientDocuments','U') IS NULL
CREATE TABLE dbo.PatientDocuments(
    Id int IDENTITY(1,1) NOT NULL CONSTRAINT PK_PatientDocuments PRIMARY KEY,
    PatientId int NOT NULL CONSTRAINT FK_PD_Patient REFERENCES dbo.Patients(Id),
    FileId uniqueidentifier NOT NULL CONSTRAINT FK_PD_File REFERENCES dbo.StoredFiles(Id),
    Category nvarchar(30) NOT NULL CONSTRAINT CK_PD_Cat CHECK (Category IN (N'Consent',N'Report',N'Referral',N'Identity',N'External',N'Other')),
    Title nvarchar(150) NOT NULL,
    VisibleToPatient bit NOT NULL CONSTRAINT DF_PD_Vis DEFAULT 0,
    UploadedBy int NULL, UploadedAt datetime2(0) NOT NULL CONSTRAINT DF_PD_At DEFAULT SYSUTCDATETIME(),
    IsDeleted bit NOT NULL CONSTRAINT DF_PD_Del DEFAULT 0);
GO

/* ---------- Hekim takvimi ve randevu ---------- */
IF OBJECT_ID(N'dbo.DoctorSchedules','U') IS NULL
CREATE TABLE dbo.DoctorSchedules(
    Id int IDENTITY(1,1) NOT NULL CONSTRAINT PK_DoctorSchedules PRIMARY KEY,
    DoctorId int NOT NULL CONSTRAINT FK_DS_Doctor REFERENCES dbo.Staff(Id),
    DayOfWeek tinyint NOT NULL CONSTRAINT CK_DS_Day CHECK (DayOfWeek BETWEEN 0 AND 6),
    StartTime time(0) NOT NULL, EndTime time(0) NOT NULL,
    SlotMinutes int NOT NULL CONSTRAINT CK_DS_Slot CHECK (SlotMinutes BETWEEN 5 AND 120),
    Room nvarchar(20) NULL,
    CONSTRAINT CK_DS_Range CHECK (EndTime > StartTime),
    CONSTRAINT UQ_DS_DoctorDay UNIQUE (DoctorId, DayOfWeek));
GO
IF OBJECT_ID(N'dbo.DoctorTimeOff','U') IS NULL
CREATE TABLE dbo.DoctorTimeOff(
    Id int IDENTITY(1,1) NOT NULL CONSTRAINT PK_DoctorTimeOff PRIMARY KEY,
    DoctorId int NOT NULL CONSTRAINT FK_DTO_Doctor REFERENCES dbo.Staff(Id),
    StartDate date NOT NULL, EndDate date NOT NULL,
    Reason nvarchar(200) NULL,
    CONSTRAINT CK_DTO_Range CHECK (EndDate >= StartDate));
GO
IF OBJECT_ID(N'dbo.Holidays','U') IS NULL
CREATE TABLE dbo.Holidays(
    HolidayDate date NOT NULL CONSTRAINT PK_Holidays PRIMARY KEY,
    NameTr nvarchar(100) NOT NULL, NameEn nvarchar(100) NOT NULL);
GO
IF OBJECT_ID(N'dbo.Appointments','U') IS NULL
CREATE TABLE dbo.Appointments(
    Id int IDENTITY(1,1) NOT NULL CONSTRAINT PK_Appointments PRIMARY KEY,
    PatientId int NOT NULL CONSTRAINT FK_Appt_Patient REFERENCES dbo.Patients(Id),
    DoctorId int NOT NULL CONSTRAINT FK_Appt_Doctor REFERENCES dbo.Staff(Id),
    SpecialtyId int NOT NULL CONSTRAINT FK_Appt_Spec REFERENCES dbo.Specialties(Id),
    StartAt datetime2(0) NOT NULL, EndAt datetime2(0) NOT NULL,
    Status nvarchar(20) NOT NULL CONSTRAINT DF_Appt_Status DEFAULT N'Scheduled'
        CONSTRAINT CK_Appt_Status CHECK (Status IN (N'Scheduled',N'CheckedIn',N'InExam',N'Completed',N'Cancelled',N'NoShow')),
    Source nvarchar(10) NOT NULL CONSTRAINT DF_Appt_Src DEFAULT N'Desktop' CONSTRAINT CK_Appt_Src CHECK (Source IN (N'Desktop',N'Web',N'Phone')),
    Notes nvarchar(500) NULL,
    CancelReason nvarchar(300) NULL,
    RescheduledFromId int NULL CONSTRAINT FK_Appt_Resched REFERENCES dbo.Appointments(Id),
    CreatedBy int NULL, CreatedAt datetime2(0) NOT NULL CONSTRAINT DF_Appt_Created DEFAULT SYSUTCDATETIME(),
    UpdatedAt datetime2(0) NULL,
    RowVer rowversion NOT NULL,
    CONSTRAINT CK_Appt_Range CHECK (EndAt > StartAt),
    INDEX IX_Appt_Doctor (DoctorId, StartAt),
    INDEX IX_Appt_Patient (PatientId, StartAt DESC),
    INDEX IX_Appt_Start (StartAt));
GO
-- Aynı hekim / aynı başlangıç saatinde iptal veya gelmedi olmayan tek randevu olabilir (çifte rezervasyon engeli).
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'UX_Appt_DoctorSlot')
    CREATE UNIQUE INDEX UX_Appt_DoctorSlot ON dbo.Appointments(DoctorId, StartAt) WHERE Status IN (N'Scheduled',N'CheckedIn',N'InExam',N'Completed');
GO
IF OBJECT_ID(N'dbo.QueueTickets','U') IS NULL
CREATE TABLE dbo.QueueTickets(
    Id int IDENTITY(1,1) NOT NULL CONSTRAINT PK_QueueTickets PRIMARY KEY,
    AppointmentId int NOT NULL CONSTRAINT FK_QT_Appt REFERENCES dbo.Appointments(Id) CONSTRAINT UQ_QT_Appt UNIQUE,
    SpecialtyId int NOT NULL CONSTRAINT FK_QT_Spec REFERENCES dbo.Specialties(Id),
    QueueDate date NOT NULL,
    TicketNo int NOT NULL,
    DisplayCode nvarchar(10) NOT NULL,
    Status nvarchar(15) NOT NULL CONSTRAINT DF_QT_Status DEFAULT N'Waiting' CONSTRAINT CK_QT_Status CHECK (Status IN (N'Waiting',N'Called',N'OnHold',N'InExam',N'Done',N'NoShow')),
    CreatedAt datetime2(0) NOT NULL CONSTRAINT DF_QT_At DEFAULT SYSUTCDATETIME(),
    CalledAt datetime2(0) NULL, CalledCount int NOT NULL CONSTRAINT DF_QT_Cnt DEFAULT 0,
    RowVer rowversion NOT NULL,
    CONSTRAINT UQ_QT_Number UNIQUE (QueueDate, SpecialtyId, TicketNo));
GO

/* ---------- Muayene ve klinik kayıtlar ---------- */
IF OBJECT_ID(N'dbo.ExamTemplates','U') IS NULL
CREATE TABLE dbo.ExamTemplates(
    Code nvarchar(30) NOT NULL CONSTRAINT PK_ExamTemplates PRIMARY KEY,
    NameTr nvarchar(100) NOT NULL, NameEn nvarchar(100) NOT NULL,
    FieldsJson nvarchar(max) NOT NULL CONSTRAINT CK_ET_Json CHECK (ISJSON(FieldsJson) = 1));
GO
IF OBJECT_ID(N'dbo.Examinations','U') IS NULL
CREATE TABLE dbo.Examinations(
    Id int IDENTITY(1,1) NOT NULL CONSTRAINT PK_Examinations PRIMARY KEY,
    PatientId int NOT NULL CONSTRAINT FK_Exam_Patient REFERENCES dbo.Patients(Id),
    DoctorId int NOT NULL CONSTRAINT FK_Exam_Doctor REFERENCES dbo.Staff(Id),
    SpecialtyId int NOT NULL CONSTRAINT FK_Exam_Spec REFERENCES dbo.Specialties(Id),
    AppointmentId int NULL CONSTRAINT FK_Exam_Appt REFERENCES dbo.Appointments(Id),
    TemplateCode nvarchar(30) NOT NULL CONSTRAINT FK_Exam_Tpl REFERENCES dbo.ExamTemplates(Code),
    Complaint nvarchar(1000) NULL,
    History nvarchar(2000) NULL,
    Findings nvarchar(2000) NULL,
    DiagnosisCode nvarchar(10) NULL,
    DiagnosisText nvarchar(300) NULL,
    PlanText nvarchar(2000) NULL,
    TemplateData nvarchar(max) NULL CONSTRAINT CK_Exam_Json CHECK (TemplateData IS NULL OR ISJSON(TemplateData) = 1),
    PatientSummary nvarchar(1000) NULL,
    Status nvarchar(10) NOT NULL CONSTRAINT DF_Exam_Status DEFAULT N'Draft' CONSTRAINT CK_Exam_Status CHECK (Status IN (N'Draft',N'Signed')),
    StartedAt datetime2(0) NOT NULL CONSTRAINT DF_Exam_At DEFAULT SYSUTCDATETIME(),
    SignedAt datetime2(0) NULL, SignedBy int NULL,
    RowVer rowversion NOT NULL,
    CONSTRAINT CK_Exam_Signed CHECK (Status = N'Draft' OR (SignedAt IS NOT NULL AND SignedBy IS NOT NULL)),
    INDEX IX_Exam_Patient (PatientId, StartedAt DESC),
    INDEX IX_Exam_Doctor (DoctorId, StartedAt DESC));
GO
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'UX_Exam_Appt')
    CREATE UNIQUE INDEX UX_Exam_Appt ON dbo.Examinations(AppointmentId) WHERE AppointmentId IS NOT NULL;
GO
IF OBJECT_ID(N'dbo.ExamAddenda','U') IS NULL
CREATE TABLE dbo.ExamAddenda(
    Id int IDENTITY(1,1) NOT NULL CONSTRAINT PK_ExamAddenda PRIMARY KEY,
    ExamId int NOT NULL CONSTRAINT FK_EA_Exam REFERENCES dbo.Examinations(Id),
    Text nvarchar(2000) NOT NULL,
    CreatedBy int NOT NULL, CreatedAt datetime2(0) NOT NULL CONSTRAINT DF_EA_At DEFAULT SYSUTCDATETIME());
GO
IF OBJECT_ID(N'dbo.Vitals','U') IS NULL
CREATE TABLE dbo.Vitals(
    Id int IDENTITY(1,1) NOT NULL CONSTRAINT PK_Vitals PRIMARY KEY,
    PatientId int NOT NULL CONSTRAINT FK_Vit_Patient REFERENCES dbo.Patients(Id),
    ExamId int NULL CONSTRAINT FK_Vit_Exam REFERENCES dbo.Examinations(Id),
    AdmissionId int NULL,
    RecordedBy int NULL, RecordedAt datetime2(0) NOT NULL CONSTRAINT DF_Vit_At DEFAULT SYSUTCDATETIME(),
    Pulse int NULL CONSTRAINT CK_Vit_Pulse CHECK (Pulse BETWEEN 20 AND 250),
    Systolic int NULL CONSTRAINT CK_Vit_Sys CHECK (Systolic BETWEEN 40 AND 280),
    Diastolic int NULL CONSTRAINT CK_Vit_Dia CHECK (Diastolic BETWEEN 20 AND 180),
    Temperature decimal(4,1) NULL CONSTRAINT CK_Vit_Temp CHECK (Temperature BETWEEN 30 AND 45),
    SpO2 int NULL CONSTRAINT CK_Vit_SpO2 CHECK (SpO2 BETWEEN 40 AND 100),
    RespRate int NULL CONSTRAINT CK_Vit_RR CHECK (RespRate BETWEEN 4 AND 80),
    WeightKg decimal(5,1) NULL CONSTRAINT CK_Vit_W CHECK (WeightKg BETWEEN 0.3 AND 400),
    HeightCm decimal(5,1) NULL CONSTRAINT CK_Vit_H CHECK (HeightCm BETWEEN 20 AND 250),
    PainScore int NULL CONSTRAINT CK_Vit_Pain CHECK (PainScore BETWEEN 0 AND 10),
    INDEX IX_Vit_Patient (PatientId, RecordedAt DESC));
GO
IF OBJECT_ID(N'dbo.Consultations','U') IS NULL
CREATE TABLE dbo.Consultations(
    Id int IDENTITY(1,1) NOT NULL CONSTRAINT PK_Consultations PRIMARY KEY,
    PatientId int NOT NULL CONSTRAINT FK_Cons_Patient REFERENCES dbo.Patients(Id),
    ExamId int NULL CONSTRAINT FK_Cons_Exam REFERENCES dbo.Examinations(Id),
    FromDoctorId int NOT NULL CONSTRAINT FK_Cons_From REFERENCES dbo.Staff(Id),
    ToSpecialtyId int NOT NULL CONSTRAINT FK_Cons_Spec REFERENCES dbo.Specialties(Id),
    ToDoctorId int NULL CONSTRAINT FK_Cons_To REFERENCES dbo.Staff(Id),
    Question nvarchar(1000) NOT NULL,
    Answer nvarchar(2000) NULL,
    Urgency nvarchar(10) NOT NULL CONSTRAINT DF_Cons_Urg DEFAULT N'Routine' CONSTRAINT CK_Cons_Urg CHECK (Urgency IN (N'Routine',N'Urgent')),
    Status nvarchar(15) NOT NULL CONSTRAINT DF_Cons_Status DEFAULT N'Requested' CONSTRAINT CK_Cons_Status CHECK (Status IN (N'Requested',N'Accepted',N'Answered',N'Cancelled')),
    CreatedAt datetime2(0) NOT NULL CONSTRAINT DF_Cons_At DEFAULT SYSUTCDATETIME(),
    AnsweredAt datetime2(0) NULL);
GO

/* ---------- Eczane ve stok ---------- */
IF OBJECT_ID(N'dbo.Warehouses','U') IS NULL
CREATE TABLE dbo.Warehouses(
    Id int IDENTITY(1,1) NOT NULL CONSTRAINT PK_Warehouses PRIMARY KEY,
    Code nvarchar(20) NOT NULL CONSTRAINT UQ_Warehouses_Code UNIQUE,
    Name nvarchar(100) NOT NULL,
    WarehouseType nvarchar(20) NOT NULL CONSTRAINT CK_WH_Type CHECK (WarehouseType IN (N'Pharmacy',N'Central',N'Department')),
    OrgUnitId int NULL CONSTRAINT FK_WH_Org REFERENCES dbo.OrgUnits(Id),
    IsActive bit NOT NULL CONSTRAINT DF_WH_Active DEFAULT 1);
GO
IF OBJECT_ID(N'dbo.Medications','U') IS NULL
CREATE TABLE dbo.Medications(
    Id int IDENTITY(1,1) NOT NULL CONSTRAINT PK_Medications PRIMARY KEY,
    Code nvarchar(20) NOT NULL CONSTRAINT UQ_Med_Code UNIQUE,
    Name nvarchar(150) NOT NULL,
    ActiveIngredient nvarchar(150) NULL,
    Form nvarchar(30) NOT NULL,
    Strength nvarchar(40) NULL,
    Unit nvarchar(20) NOT NULL,
    CriticalLevel int NOT NULL CONSTRAINT DF_Med_Crit DEFAULT 20 CONSTRAINT CK_Med_Crit CHECK (CriticalLevel >= 0),
    UnitPrice decimal(18,2) NOT NULL CONSTRAINT CK_Med_Price CHECK (UnitPrice >= 0),
    IsActive bit NOT NULL CONSTRAINT DF_Med_Active DEFAULT 1);
GO
IF OBJECT_ID(N'dbo.MedicationLots','U') IS NULL
CREATE TABLE dbo.MedicationLots(
    Id int IDENTITY(1,1) NOT NULL CONSTRAINT PK_MedicationLots PRIMARY KEY,
    MedicationId int NOT NULL CONSTRAINT FK_ML_Med REFERENCES dbo.Medications(Id),
    WarehouseId int NOT NULL CONSTRAINT FK_ML_WH REFERENCES dbo.Warehouses(Id),
    LotNo nvarchar(30) NOT NULL,
    ExpiryDate date NOT NULL,
    Quantity int NOT NULL CONSTRAINT CK_ML_Qty CHECK (Quantity >= 0),
    ReceivedAt datetime2(0) NOT NULL CONSTRAINT DF_ML_At DEFAULT SYSUTCDATETIME(),
    RowVer rowversion NOT NULL,
    CONSTRAINT UQ_ML_Lot UNIQUE (MedicationId, WarehouseId, LotNo));
GO
IF OBJECT_ID(N'dbo.Prescriptions','U') IS NULL
CREATE TABLE dbo.Prescriptions(
    Id int IDENTITY(1,1) NOT NULL CONSTRAINT PK_Prescriptions PRIMARY KEY,
    PrescriptionNo nvarchar(20) NOT NULL CONSTRAINT UQ_Rx_No UNIQUE,
    PatientId int NOT NULL CONSTRAINT FK_Rx_Patient REFERENCES dbo.Patients(Id),
    ExamId int NULL CONSTRAINT FK_Rx_Exam REFERENCES dbo.Examinations(Id),
    DoctorId int NOT NULL CONSTRAINT FK_Rx_Doctor REFERENCES dbo.Staff(Id),
    Status nvarchar(20) NOT NULL CONSTRAINT DF_Rx_Status DEFAULT N'Active' CONSTRAINT CK_Rx_Status CHECK (Status IN (N'Active',N'PartiallyDispensed',N'Dispensed',N'Cancelled')),
    Notes nvarchar(500) NULL,
    CreatedAt datetime2(0) NOT NULL CONSTRAINT DF_Rx_At DEFAULT SYSUTCDATETIME(),
    RowVer rowversion NOT NULL,
    INDEX IX_Rx_Patient (PatientId, CreatedAt DESC));
GO
IF OBJECT_ID(N'dbo.PrescriptionItems','U') IS NULL
CREATE TABLE dbo.PrescriptionItems(
    Id int IDENTITY(1,1) NOT NULL CONSTRAINT PK_PrescriptionItems PRIMARY KEY,
    PrescriptionId int NOT NULL CONSTRAINT FK_RxI_Rx REFERENCES dbo.Prescriptions(Id),
    MedicationId int NOT NULL CONSTRAINT FK_RxI_Med REFERENCES dbo.Medications(Id),
    Dosage nvarchar(60) NOT NULL,
    Frequency nvarchar(60) NOT NULL,
    Days int NOT NULL CONSTRAINT CK_RxI_Days CHECK (Days BETWEEN 1 AND 365),
    Quantity int NOT NULL CONSTRAINT CK_RxI_Qty CHECK (Quantity > 0),
    DispensedQty int NOT NULL CONSTRAINT DF_RxI_Disp DEFAULT 0,
    CONSTRAINT CK_RxI_Disp CHECK (DispensedQty BETWEEN 0 AND Quantity));
GO
IF OBJECT_ID(N'dbo.Materials','U') IS NULL
CREATE TABLE dbo.Materials(
    Id int IDENTITY(1,1) NOT NULL CONSTRAINT PK_Materials PRIMARY KEY,
    Code nvarchar(20) NOT NULL CONSTRAINT UQ_Mat_Code UNIQUE,
    Name nvarchar(150) NOT NULL,
    Category nvarchar(40) NOT NULL,
    Unit nvarchar(20) NOT NULL,
    CriticalLevel int NOT NULL CONSTRAINT DF_Mat_Crit DEFAULT 10 CONSTRAINT CK_Mat_Crit CHECK (CriticalLevel >= 0),
    LastUnitPrice decimal(18,2) NOT NULL CONSTRAINT DF_Mat_Price DEFAULT 0 CONSTRAINT CK_Mat_Price CHECK (LastUnitPrice >= 0),
    IsActive bit NOT NULL CONSTRAINT DF_Mat_Active DEFAULT 1);
GO
IF OBJECT_ID(N'dbo.StockItems','U') IS NULL
CREATE TABLE dbo.StockItems(
    Id int IDENTITY(1,1) NOT NULL CONSTRAINT PK_StockItems PRIMARY KEY,
    WarehouseId int NOT NULL CONSTRAINT FK_SI_WH REFERENCES dbo.Warehouses(Id),
    MaterialId int NOT NULL CONSTRAINT FK_SI_Mat REFERENCES dbo.Materials(Id),
    Quantity int NOT NULL CONSTRAINT CK_SI_Qty CHECK (Quantity >= 0),
    ExpiryDate date NULL,
    RowVer rowversion NOT NULL,
    CONSTRAINT UQ_SI UNIQUE (WarehouseId, MaterialId));
GO
IF OBJECT_ID(N'dbo.StockMovements','U') IS NULL
CREATE TABLE dbo.StockMovements(
    Id bigint IDENTITY(1,1) NOT NULL CONSTRAINT PK_StockMovements PRIMARY KEY,
    ItemKind nvarchar(10) NOT NULL CONSTRAINT CK_SM_Kind CHECK (ItemKind IN (N'Medication',N'Material')),
    ItemId int NOT NULL,
    LotId int NULL,
    WarehouseId int NOT NULL CONSTRAINT FK_SM_WH REFERENCES dbo.Warehouses(Id),
    MovementType nvarchar(15) NOT NULL CONSTRAINT CK_SM_Type CHECK (MovementType IN (N'In',N'Out',N'TransferOut',N'TransferIn',N'CountAdjust',N'Dispense',N'Return',N'Receipt',N'Issue')),
    Quantity int NOT NULL CONSTRAINT CK_SM_Qty CHECK (Quantity <> 0),
    RefType nvarchar(30) NULL, RefId int NULL,
    Note nvarchar(300) NULL,
    At datetime2(0) NOT NULL CONSTRAINT DF_SM_At DEFAULT SYSUTCDATETIME(),
    ByUserId int NULL,
    INDEX IX_SM_Item (ItemKind, ItemId, At DESC));
GO
IF OBJECT_ID(N'dbo.StockCounts','U') IS NULL
CREATE TABLE dbo.StockCounts(
    Id int IDENTITY(1,1) NOT NULL CONSTRAINT PK_StockCounts PRIMARY KEY,
    WarehouseId int NOT NULL CONSTRAINT FK_SC_WH REFERENCES dbo.Warehouses(Id),
    Status nvarchar(15) NOT NULL CONSTRAINT DF_SC_Status DEFAULT N'Open' CONSTRAINT CK_SC_Status CHECK (Status IN (N'Open',N'Submitted',N'Approved',N'Rejected')),
    CreatedBy int NOT NULL, CreatedAt datetime2(0) NOT NULL CONSTRAINT DF_SC_At DEFAULT SYSUTCDATETIME(),
    SubmittedAt datetime2(0) NULL,
    ApprovedBy int NULL, ApprovedAt datetime2(0) NULL,
    Note nvarchar(300) NULL,
    RowVer rowversion NOT NULL);
GO
IF OBJECT_ID(N'dbo.StockCountLines','U') IS NULL
CREATE TABLE dbo.StockCountLines(
    Id int IDENTITY(1,1) NOT NULL CONSTRAINT PK_StockCountLines PRIMARY KEY,
    CountId int NOT NULL CONSTRAINT FK_SCL_Count REFERENCES dbo.StockCounts(Id),
    MaterialId int NOT NULL CONSTRAINT FK_SCL_Mat REFERENCES dbo.Materials(Id),
    SystemQty int NOT NULL,
    CountedQty int NULL CONSTRAINT CK_SCL_Counted CHECK (CountedQty IS NULL OR CountedQty >= 0),
    CONSTRAINT UQ_SCL UNIQUE (CountId, MaterialId));
GO
IF OBJECT_ID(N'dbo.StockTransfers','U') IS NULL
CREATE TABLE dbo.StockTransfers(
    Id int IDENTITY(1,1) NOT NULL CONSTRAINT PK_StockTransfers PRIMARY KEY,
    TransferNo nvarchar(20) NOT NULL CONSTRAINT UQ_ST_No UNIQUE,
    FromWarehouseId int NOT NULL CONSTRAINT FK_ST_From REFERENCES dbo.Warehouses(Id),
    ToWarehouseId int NOT NULL CONSTRAINT FK_ST_To REFERENCES dbo.Warehouses(Id),
    MaterialId int NOT NULL CONSTRAINT FK_ST_Mat REFERENCES dbo.Materials(Id),
    Quantity int NOT NULL CONSTRAINT CK_ST_Qty CHECK (Quantity > 0),
    Status nvarchar(15) NOT NULL CONSTRAINT DF_ST_Status DEFAULT N'Requested' CONSTRAINT CK_ST_Status CHECK (Status IN (N'Requested',N'Shipped',N'Received',N'Cancelled')),
    RequestedBy int NOT NULL, RequestedAt datetime2(0) NOT NULL CONSTRAINT DF_ST_At DEFAULT SYSUTCDATETIME(),
    ShippedAt datetime2(0) NULL, ReceivedAt datetime2(0) NULL, ReceivedBy int NULL,
    RowVer rowversion NOT NULL,
    CONSTRAINT CK_ST_Diff CHECK (FromWarehouseId <> ToWarehouseId));
GO

/* ---------- Laboratuvar (LIS) ---------- */
IF OBJECT_ID(N'dbo.LabTests','U') IS NULL
CREATE TABLE dbo.LabTests(
    Id int IDENTITY(1,1) NOT NULL CONSTRAINT PK_LabTests PRIMARY KEY,
    Code nvarchar(20) NOT NULL CONSTRAINT UQ_LT_Code UNIQUE,
    NameTr nvarchar(100) NOT NULL, NameEn nvarchar(100) NOT NULL,
    Category nvarchar(30) NOT NULL,
    SampleType nvarchar(20) NOT NULL,
    Unit nvarchar(20) NOT NULL,
    RefLow decimal(12,3) NULL, RefHigh decimal(12,3) NULL,
    RefLowF decimal(12,3) NULL, RefHighF decimal(12,3) NULL,
    Price decimal(18,2) NOT NULL CONSTRAINT CK_LT_Price CHECK (Price >= 0),
    IsActive bit NOT NULL CONSTRAINT DF_LT_Active DEFAULT 1);
GO
IF OBJECT_ID(N'dbo.LabOrders','U') IS NULL
CREATE TABLE dbo.LabOrders(
    Id int IDENTITY(1,1) NOT NULL CONSTRAINT PK_LabOrders PRIMARY KEY,
    SampleNo nvarchar(20) NOT NULL CONSTRAINT UQ_LO_Sample UNIQUE,
    PatientId int NOT NULL CONSTRAINT FK_LO_Patient REFERENCES dbo.Patients(Id),
    ExamId int NULL CONSTRAINT FK_LO_Exam REFERENCES dbo.Examinations(Id),
    OrderedBy int NOT NULL CONSTRAINT FK_LO_Doctor REFERENCES dbo.Staff(Id),
    OrderedAt datetime2(0) NOT NULL CONSTRAINT DF_LO_At DEFAULT SYSUTCDATETIME(),
    Priority nvarchar(10) NOT NULL CONSTRAINT DF_LO_Prio DEFAULT N'Routine' CONSTRAINT CK_LO_Prio CHECK (Priority IN (N'Routine',N'Urgent')),
    SampleType nvarchar(20) NOT NULL,
    Status nvarchar(15) NOT NULL CONSTRAINT DF_LO_Status DEFAULT N'Ordered'
        CONSTRAINT CK_LO_Status CHECK (Status IN (N'Ordered',N'Collected',N'Accepted',N'Rejected',N'Resulted',N'Approved',N'Cancelled')),
    CollectedAt datetime2(0) NULL, CollectedBy int NULL,
    AcceptedAt datetime2(0) NULL, AcceptedBy int NULL,
    RejectReason nvarchar(300) NULL,
    ResultedAt datetime2(0) NULL,
    ApprovedAt datetime2(0) NULL, ApprovedBy int NULL CONSTRAINT FK_LO_ApprovedBy REFERENCES dbo.Staff(Id),
    RowVer rowversion NOT NULL,
    CONSTRAINT CK_LO_Approved CHECK (Status <> N'Approved' OR (ApprovedAt IS NOT NULL AND ApprovedBy IS NOT NULL)),
    INDEX IX_LO_Patient (PatientId, OrderedAt DESC),
    INDEX IX_LO_Status (Status, OrderedAt));
GO
IF OBJECT_ID(N'dbo.LabResults','U') IS NULL
CREATE TABLE dbo.LabResults(
    Id int IDENTITY(1,1) NOT NULL CONSTRAINT PK_LabResults PRIMARY KEY,
    LabOrderId int NOT NULL CONSTRAINT FK_LR_Order REFERENCES dbo.LabOrders(Id),
    LabTestId int NOT NULL CONSTRAINT FK_LR_Test REFERENCES dbo.LabTests(Id),
    ValueNumeric decimal(12,3) NULL,
    ValueText nvarchar(200) NULL,
    Unit nvarchar(20) NOT NULL,
    RefLow decimal(12,3) NULL, RefHigh decimal(12,3) NULL,
    Flag char(1) NULL CONSTRAINT CK_LR_Flag CHECK (Flag IN ('N','H','L')),
    Version int NOT NULL CONSTRAINT DF_LR_Ver DEFAULT 1,
    EnteredBy int NULL, EnteredAt datetime2(0) NULL,
    CONSTRAINT UQ_LR UNIQUE (LabOrderId, LabTestId));
GO

/* ---------- Radyoloji / PACS ---------- */
IF OBJECT_ID(N'dbo.RadiologyProcedures','U') IS NULL
CREATE TABLE dbo.RadiologyProcedures(
    Id int IDENTITY(1,1) NOT NULL CONSTRAINT PK_RadiologyProcedures PRIMARY KEY,
    Code nvarchar(20) NOT NULL CONSTRAINT UQ_RP_Code UNIQUE,
    NameTr nvarchar(120) NOT NULL, NameEn nvarchar(120) NOT NULL,
    Modality nvarchar(5) NOT NULL CONSTRAINT CK_RP_Mod CHECK (Modality IN (N'CR',N'DX',N'CT',N'MR',N'US',N'MG',N'NM')),
    BodyPart nvarchar(40) NOT NULL,
    Price decimal(18,2) NOT NULL CONSTRAINT CK_RP_Price CHECK (Price >= 0));
GO
IF OBJECT_ID(N'dbo.RadiologyOrders','U') IS NULL
CREATE TABLE dbo.RadiologyOrders(
    Id int IDENTITY(1,1) NOT NULL CONSTRAINT PK_RadiologyOrders PRIMARY KEY,
    AccessionNo nvarchar(20) NOT NULL CONSTRAINT UQ_RO_Acc UNIQUE,
    PatientId int NOT NULL CONSTRAINT FK_RO_Patient REFERENCES dbo.Patients(Id),
    ExamId int NULL CONSTRAINT FK_RO_Exam REFERENCES dbo.Examinations(Id),
    ProcedureId int NOT NULL CONSTRAINT FK_RO_Proc REFERENCES dbo.RadiologyProcedures(Id),
    OrderedBy int NOT NULL CONSTRAINT FK_RO_Doctor REFERENCES dbo.Staff(Id),
    OrderedAt datetime2(0) NOT NULL CONSTRAINT DF_RO_At DEFAULT SYSUTCDATETIME(),
    Priority nvarchar(10) NOT NULL CONSTRAINT DF_RO_Prio DEFAULT N'Routine' CONSTRAINT CK_RO_Prio CHECK (Priority IN (N'Routine',N'Urgent')),
    ClinicalInfo nvarchar(500) NULL,
    Status nvarchar(20) NOT NULL CONSTRAINT DF_RO_Status DEFAULT N'Requested'
        CONSTRAINT CK_RO_Status CHECK (Status IN (N'Requested',N'Scheduled',N'ImagesReady',N'Reporting',N'PendingApproval',N'Approved',N'Cancelled')),
    ScheduledAt datetime2(0) NULL,
    PerformedAt datetime2(0) NULL, TechnicianId int NULL CONSTRAINT FK_RO_Tech REFERENCES dbo.Staff(Id),
    ApprovedAt datetime2(0) NULL, ApprovedBy int NULL CONSTRAINT FK_RO_ApprovedBy REFERENCES dbo.Staff(Id),
    ArchivedAt datetime2(0) NULL,
    RowVer rowversion NOT NULL,
    CONSTRAINT CK_RO_Approved CHECK (Status <> N'Approved' OR (ApprovedAt IS NOT NULL AND ApprovedBy IS NOT NULL AND PerformedAt IS NOT NULL)),
    INDEX IX_RO_Patient (PatientId, OrderedAt DESC),
    INDEX IX_RO_Status (Status, OrderedAt));
GO
IF OBJECT_ID(N'dbo.RadiologySeries','U') IS NULL
CREATE TABLE dbo.RadiologySeries(
    Id int IDENTITY(1,1) NOT NULL CONSTRAINT PK_RadiologySeries PRIMARY KEY,
    OrderId int NOT NULL CONSTRAINT FK_RS_Order REFERENCES dbo.RadiologyOrders(Id),
    SeriesNo int NOT NULL,
    Description nvarchar(120) NOT NULL,
    Modality nvarchar(5) NOT NULL,
    SeriesUid nvarchar(64) NULL,
    CONSTRAINT UQ_RS UNIQUE (OrderId, SeriesNo));
GO
IF OBJECT_ID(N'dbo.RadiologyImages','U') IS NULL
CREATE TABLE dbo.RadiologyImages(
    Id int IDENTITY(1,1) NOT NULL CONSTRAINT PK_RadiologyImages PRIMARY KEY,
    SeriesId int NOT NULL CONSTRAINT FK_RI_Series REFERENCES dbo.RadiologySeries(Id),
    InstanceNo int NOT NULL,
    FileId uniqueidentifier NOT NULL CONSTRAINT FK_RI_File REFERENCES dbo.StoredFiles(Id),
    PreviewFileId uniqueidentifier NULL CONSTRAINT FK_RI_Preview REFERENCES dbo.StoredFiles(Id),
    Format nvarchar(10) NOT NULL CONSTRAINT CK_RI_Fmt CHECK (Format IN (N'DICOM',N'PNG',N'JPEG')),
    Width int NOT NULL CONSTRAINT CK_RI_W CHECK (Width BETWEEN 1 AND 16384),
    Height int NOT NULL CONSTRAINT CK_RI_H CHECK (Height BETWEEN 1 AND 16384),
    FrameCount int NOT NULL CONSTRAINT DF_RI_Frames DEFAULT 1,
    PixelSpacingRow decimal(10,5) NULL, PixelSpacingCol decimal(10,5) NULL,
    WindowCenter decimal(10,2) NULL, WindowWidth decimal(10,2) NULL,
    SopInstanceUid nvarchar(64) NULL,
    TransferSyntax nvarchar(64) NULL,
    IsSimulation bit NOT NULL,
    SourceNote nvarchar(300) NULL,
    UploadedBy int NULL, UploadedAt datetime2(0) NOT NULL CONSTRAINT DF_RI_At DEFAULT SYSUTCDATETIME(),
    CONSTRAINT UQ_RI UNIQUE (SeriesId, InstanceNo));
GO
IF OBJECT_ID(N'dbo.RadiologyReports','U') IS NULL
CREATE TABLE dbo.RadiologyReports(
    Id int IDENTITY(1,1) NOT NULL CONSTRAINT PK_RadiologyReports PRIMARY KEY,
    OrderId int NOT NULL CONSTRAINT FK_RR_Order REFERENCES dbo.RadiologyOrders(Id),
    Version int NOT NULL,
    Findings nvarchar(4000) NOT NULL,
    Impression nvarchar(2000) NOT NULL,
    IsAddendum bit NOT NULL CONSTRAINT DF_RR_Add DEFAULT 0,
    Status nvarchar(15) NOT NULL CONSTRAINT CK_RR_Status CHECK (Status IN (N'Draft',N'Submitted',N'Approved',N'Superseded')),
    AuthorId int NOT NULL CONSTRAINT FK_RR_Author REFERENCES dbo.Staff(Id),
    CreatedAt datetime2(0) NOT NULL CONSTRAINT DF_RR_At DEFAULT SYSUTCDATETIME(),
    ApprovedBy int NULL CONSTRAINT FK_RR_ApprovedBy REFERENCES dbo.Staff(Id), ApprovedAt datetime2(0) NULL,
    CONSTRAINT UQ_RR UNIQUE (OrderId, Version));
GO

/* ---------- Yataklı servis, acil, ameliyathane ---------- */
IF OBJECT_ID(N'dbo.Wards','U') IS NULL
CREATE TABLE dbo.Wards(
    Id int IDENTITY(1,1) NOT NULL CONSTRAINT PK_Wards PRIMARY KEY,
    Code nvarchar(20) NOT NULL CONSTRAINT UQ_Wards_Code UNIQUE,
    Name nvarchar(100) NOT NULL,
    WardType nvarchar(20) NOT NULL CONSTRAINT CK_Wards_Type CHECK (WardType IN (N'General',N'ICU',N'NICU',N'CCU',N'PICU',N'Maternity',N'Surgical',N'Palliative',N'Oncology')),
    OrgUnitId int NOT NULL CONSTRAINT FK_Wards_Org REFERENCES dbo.OrgUnits(Id),
    Floor int NOT NULL,
    IsActive bit NOT NULL CONSTRAINT DF_Wards_Active DEFAULT 1);
GO
IF OBJECT_ID(N'dbo.Beds','U') IS NULL
CREATE TABLE dbo.Beds(
    Id int IDENTITY(1,1) NOT NULL CONSTRAINT PK_Beds PRIMARY KEY,
    WardId int NOT NULL CONSTRAINT FK_Beds_Ward REFERENCES dbo.Wards(Id),
    RoomNo nvarchar(10) NOT NULL,
    BedNo nvarchar(10) NOT NULL,
    Status nvarchar(15) NOT NULL CONSTRAINT DF_Beds_Status DEFAULT N'Available' CONSTRAINT CK_Beds_Status CHECK (Status IN (N'Available',N'Occupied',N'Reserved',N'Cleaning',N'OutOfService')),
    RowVer rowversion NOT NULL,
    CONSTRAINT UQ_Beds UNIQUE (WardId, RoomNo, BedNo));
GO
IF OBJECT_ID(N'dbo.Admissions','U') IS NULL
CREATE TABLE dbo.Admissions(
    Id int IDENTITY(1,1) NOT NULL CONSTRAINT PK_Admissions PRIMARY KEY,
    PatientId int NOT NULL CONSTRAINT FK_Adm_Patient REFERENCES dbo.Patients(Id),
    BedId int NOT NULL CONSTRAINT FK_Adm_Bed REFERENCES dbo.Beds(Id),
    DoctorId int NOT NULL CONSTRAINT FK_Adm_Doctor REFERENCES dbo.Staff(Id),
    SpecialtyId int NOT NULL CONSTRAINT FK_Adm_Spec REFERENCES dbo.Specialties(Id),
    Source nvarchar(15) NOT NULL CONSTRAINT CK_Adm_Src CHECK (Source IN (N'Outpatient',N'Emergency',N'Surgery',N'Transfer')),
    Reason nvarchar(500) NOT NULL,
    AdmittedAt datetime2(0) NOT NULL,
    DischargedAt datetime2(0) NULL,
    DischargeSummary nvarchar(2000) NULL,
    Status nvarchar(15) NOT NULL CONSTRAINT DF_Adm_Status DEFAULT N'Active' CONSTRAINT CK_Adm_Status CHECK (Status IN (N'Active',N'Discharged',N'Cancelled')),
    RowVer rowversion NOT NULL,
    CONSTRAINT CK_Adm_Disch CHECK (Status <> N'Discharged' OR DischargedAt IS NOT NULL),
    INDEX IX_Adm_Patient (PatientId, AdmittedAt DESC));
GO
-- Bir yatakta ve bir hastada aynı anda tek aktif yatış (çifte atama engeli).
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'UX_Adm_ActiveBed')
    CREATE UNIQUE INDEX UX_Adm_ActiveBed ON dbo.Admissions(BedId) WHERE Status = N'Active';
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'UX_Adm_ActivePatient')
    CREATE UNIQUE INDEX UX_Adm_ActivePatient ON dbo.Admissions(PatientId) WHERE Status = N'Active';
GO
IF NOT EXISTS (SELECT 1 FROM sys.foreign_keys WHERE name = N'FK_Vit_Adm')
    ALTER TABLE dbo.Vitals ADD CONSTRAINT FK_Vit_Adm FOREIGN KEY (AdmissionId) REFERENCES dbo.Admissions(Id);
GO
IF OBJECT_ID(N'dbo.BedTransfers','U') IS NULL
CREATE TABLE dbo.BedTransfers(
    Id int IDENTITY(1,1) NOT NULL CONSTRAINT PK_BedTransfers PRIMARY KEY,
    AdmissionId int NOT NULL CONSTRAINT FK_BT_Adm REFERENCES dbo.Admissions(Id),
    FromBedId int NOT NULL CONSTRAINT FK_BT_From REFERENCES dbo.Beds(Id),
    ToBedId int NOT NULL CONSTRAINT FK_BT_To REFERENCES dbo.Beds(Id),
    Reason nvarchar(300) NULL,
    At datetime2(0) NOT NULL CONSTRAINT DF_BT_At DEFAULT SYSUTCDATETIME(), ByUserId int NULL);
GO
IF OBJECT_ID(N'dbo.IcuObservations','U') IS NULL
CREATE TABLE dbo.IcuObservations(
    Id int IDENTITY(1,1) NOT NULL CONSTRAINT PK_IcuObservations PRIMARY KEY,
    AdmissionId int NOT NULL CONSTRAINT FK_ICU_Adm REFERENCES dbo.Admissions(Id),
    At datetime2(0) NOT NULL,
    Pulse int NULL, Systolic int NULL, Diastolic int NULL, SpO2 int NULL,
    Gcs int NULL CONSTRAINT CK_ICU_Gcs CHECK (Gcs IS NULL OR Gcs BETWEEN 3 AND 15),
    VentilationMode nvarchar(30) NULL,
    FluidInMl int NULL, FluidOutMl int NULL,
    Note nvarchar(500) NULL,
    RecordedBy int NOT NULL CONSTRAINT FK_ICU_By REFERENCES dbo.Staff(Id));
GO
IF OBJECT_ID(N'dbo.NursingTasks','U') IS NULL
CREATE TABLE dbo.NursingTasks(
    Id int IDENTITY(1,1) NOT NULL CONSTRAINT PK_NursingTasks PRIMARY KEY,
    PatientId int NOT NULL CONSTRAINT FK_NT_Patient REFERENCES dbo.Patients(Id),
    AdmissionId int NULL CONSTRAINT FK_NT_Adm REFERENCES dbo.Admissions(Id),
    AssignedNurseId int NOT NULL CONSTRAINT FK_NT_Nurse REFERENCES dbo.Staff(Id),
    TaskType nvarchar(20) NOT NULL CONSTRAINT CK_NT_Type CHECK (TaskType IN (N'Vitals',N'Medication',N'WoundCare',N'Mobilization',N'Hygiene',N'Education',N'Other')),
    Description nvarchar(500) NOT NULL,
    DueAt datetime2(0) NOT NULL,
    Status nvarchar(15) NOT NULL CONSTRAINT DF_NT_Status DEFAULT N'Pending' CONSTRAINT CK_NT_Status CHECK (Status IN (N'Pending',N'Done',N'Skipped')),
    CompletedAt datetime2(0) NULL, Note nvarchar(500) NULL,
    INDEX IX_NT_Nurse (AssignedNurseId, Status, DueAt));
GO
IF OBJECT_ID(N'dbo.MedicationAdministrations','U') IS NULL
CREATE TABLE dbo.MedicationAdministrations(
    Id int IDENTITY(1,1) NOT NULL CONSTRAINT PK_MedAdmin PRIMARY KEY,
    PatientId int NOT NULL CONSTRAINT FK_MA_Patient REFERENCES dbo.Patients(Id),
    AdmissionId int NULL CONSTRAINT FK_MA_Adm REFERENCES dbo.Admissions(Id),
    MedicationId int NOT NULL CONSTRAINT FK_MA_Med REFERENCES dbo.Medications(Id),
    DoseText nvarchar(60) NOT NULL,
    Route nvarchar(20) NOT NULL,
    AdministeredBy int NOT NULL CONSTRAINT FK_MA_Nurse REFERENCES dbo.Staff(Id),
    At datetime2(0) NOT NULL,
    Note nvarchar(300) NULL);
GO
IF OBJECT_ID(N'dbo.ShiftHandovers','U') IS NULL
CREATE TABLE dbo.ShiftHandovers(
    Id int IDENTITY(1,1) NOT NULL CONSTRAINT PK_ShiftHandovers PRIMARY KEY,
    WardId int NOT NULL CONSTRAINT FK_SH_Ward REFERENCES dbo.Wards(Id),
    FromNurseId int NOT NULL CONSTRAINT FK_SH_From REFERENCES dbo.Staff(Id),
    ToNurseId int NOT NULL CONSTRAINT FK_SH_To REFERENCES dbo.Staff(Id),
    At datetime2(0) NOT NULL CONSTRAINT DF_SH_At DEFAULT SYSUTCDATETIME(),
    Note nvarchar(1000) NOT NULL,
    AcknowledgedAt datetime2(0) NULL);
GO
IF OBJECT_ID(N'dbo.EmergencyVisits','U') IS NULL
CREATE TABLE dbo.EmergencyVisits(
    Id int IDENTITY(1,1) NOT NULL CONSTRAINT PK_EmergencyVisits PRIMARY KEY,
    PatientId int NOT NULL CONSTRAINT FK_ER_Patient REFERENCES dbo.Patients(Id),
    ArrivedAt datetime2(0) NOT NULL,
    ArrivalMode nvarchar(15) NOT NULL CONSTRAINT CK_ER_Mode CHECK (ArrivalMode IN (N'WalkIn',N'Ambulance',N'Referral')),
    TriageCategory nvarchar(10) NOT NULL CONSTRAINT CK_ER_Triage CHECK (TriageCategory IN (N'Red',N'Yellow',N'Green')),
    Complaint nvarchar(500) NOT NULL,
    Status nvarchar(15) NOT NULL CONSTRAINT DF_ER_Status DEFAULT N'Waiting' CONSTRAINT CK_ER_Status CHECK (Status IN (N'Waiting',N'InTreatment',N'Observation',N'Admitted',N'Discharged',N'Referred')),
    DoctorId int NULL CONSTRAINT FK_ER_Doctor REFERENCES dbo.Staff(Id),
    DispositionAt datetime2(0) NULL,
    DispositionNote nvarchar(500) NULL,
    AdmissionId int NULL CONSTRAINT FK_ER_Adm REFERENCES dbo.Admissions(Id),
    RowVer rowversion NOT NULL,
    INDEX IX_ER_Status (Status, ArrivedAt));
GO
IF OBJECT_ID(N'dbo.OperatingRooms','U') IS NULL
CREATE TABLE dbo.OperatingRooms(
    Id int IDENTITY(1,1) NOT NULL CONSTRAINT PK_OperatingRooms PRIMARY KEY,
    Name nvarchar(40) NOT NULL CONSTRAINT UQ_OR_Name UNIQUE,
    IsActive bit NOT NULL CONSTRAINT DF_OR_Active DEFAULT 1);
GO
IF OBJECT_ID(N'dbo.Surgeries','U') IS NULL
CREATE TABLE dbo.Surgeries(
    Id int IDENTITY(1,1) NOT NULL CONSTRAINT PK_Surgeries PRIMARY KEY,
    PatientId int NOT NULL CONSTRAINT FK_Surg_Patient REFERENCES dbo.Patients(Id),
    OperatingRoomId int NOT NULL CONSTRAINT FK_Surg_OR REFERENCES dbo.OperatingRooms(Id),
    SurgeonId int NOT NULL CONSTRAINT FK_Surg_Surgeon REFERENCES dbo.Staff(Id),
    AnesthetistId int NULL CONSTRAINT FK_Surg_Anest REFERENCES dbo.Staff(Id),
    SpecialtyId int NOT NULL CONSTRAINT FK_Surg_Spec REFERENCES dbo.Specialties(Id),
    ProcedureName nvarchar(150) NOT NULL,
    ScheduledStart datetime2(0) NOT NULL, ScheduledEnd datetime2(0) NOT NULL,
    ActualStart datetime2(0) NULL, ActualEnd datetime2(0) NULL,
    Status nvarchar(15) NOT NULL CONSTRAINT DF_Surg_Status DEFAULT N'Planned' CONSTRAINT CK_Surg_Status CHECK (Status IN (N'Planned',N'Preparing',N'InProgress',N'Completed',N'Cancelled')),
    ChecklistDone bit NOT NULL CONSTRAINT DF_Surg_Chk DEFAULT 0,
    Notes nvarchar(1000) NULL,
    RowVer rowversion NOT NULL,
    CONSTRAINT CK_Surg_Range CHECK (ScheduledEnd > ScheduledStart),
    INDEX IX_Surg_OR (OperatingRoomId, ScheduledStart));
GO

/* ---------- Özel üniteler (her biri kendi alanlarıyla) ---------- */
IF OBJECT_ID(N'dbo.DeliveryRecords','U') IS NULL
CREATE TABLE dbo.DeliveryRecords(
    Id int IDENTITY(1,1) NOT NULL CONSTRAINT PK_DeliveryRecords PRIMARY KEY,
    PatientId int NOT NULL CONSTRAINT FK_Del_Patient REFERENCES dbo.Patients(Id),
    DoctorId int NOT NULL CONSTRAINT FK_Del_Doctor REFERENCES dbo.Staff(Id),
    MidwifeId int NULL CONSTRAINT FK_Del_Mw REFERENCES dbo.Staff(Id),
    GestationWeeks int NOT NULL CONSTRAINT CK_Del_GW CHECK (GestationWeeks BETWEEN 20 AND 44),
    Status nvarchar(15) NOT NULL CONSTRAINT CK_Del_Status CHECK (Status IN (N'Planned',N'InLabor',N'Delivered',N'Cancelled')),
    DeliveryType nvarchar(15) NULL CONSTRAINT CK_Del_Type CHECK (DeliveryType IN (N'Vaginal',N'Cesarean')),
    PlannedAt datetime2(0) NOT NULL, DeliveredAt datetime2(0) NULL,
    BabyWeightGr int NULL CONSTRAINT CK_Del_Weight CHECK (BabyWeightGr BETWEEN 300 AND 6500),
    Apgar1 int NULL, Apgar5 int NULL,
    Note nvarchar(500) NULL);
GO
IF OBJECT_ID(N'dbo.DialysisSessions','U') IS NULL
CREATE TABLE dbo.DialysisSessions(
    Id int IDENTITY(1,1) NOT NULL CONSTRAINT PK_DialysisSessions PRIMARY KEY,
    PatientId int NOT NULL CONSTRAINT FK_Dia_Patient REFERENCES dbo.Patients(Id),
    MachineNo nvarchar(10) NOT NULL,
    NurseId int NOT NULL CONSTRAINT FK_Dia_Nurse REFERENCES dbo.Staff(Id),
    PlannedAt datetime2(0) NOT NULL,
    DurationMin int NOT NULL CONSTRAINT CK_Dia_Dur CHECK (DurationMin BETWEEN 60 AND 480),
    PreWeightKg decimal(5,1) NULL, PostWeightKg decimal(5,1) NULL,
    Status nvarchar(15) NOT NULL CONSTRAINT CK_Dia_Status CHECK (Status IN (N'Planned',N'InProgress',N'Completed',N'Cancelled')),
    Note nvarchar(500) NULL);
GO
IF OBJECT_ID(N'dbo.ChemoSessions','U') IS NULL
CREATE TABLE dbo.ChemoSessions(
    Id int IDENTITY(1,1) NOT NULL CONSTRAINT PK_ChemoSessions PRIMARY KEY,
    PatientId int NOT NULL CONSTRAINT FK_Chemo_Patient REFERENCES dbo.Patients(Id),
    OncologistId int NOT NULL CONSTRAINT FK_Chemo_Doctor REFERENCES dbo.Staff(Id),
    ProtocolName nvarchar(80) NOT NULL,
    CycleNo int NOT NULL CONSTRAINT CK_Chemo_Cycle CHECK (CycleNo BETWEEN 1 AND 50),
    PlannedAt datetime2(0) NOT NULL,
    Chair nvarchar(10) NULL,
    PharmacyVerified bit NOT NULL CONSTRAINT DF_Chemo_Ph DEFAULT 0,
    Status nvarchar(15) NOT NULL CONSTRAINT CK_Chemo_Status CHECK (Status IN (N'Planned',N'Verified',N'Administered',N'Postponed',N'Cancelled')),
    Note nvarchar(500) NULL);
GO
IF OBJECT_ID(N'dbo.NuclearMedicineStudies','U') IS NULL
CREATE TABLE dbo.NuclearMedicineStudies(
    Id int IDENTITY(1,1) NOT NULL CONSTRAINT PK_NuclearStudies PRIMARY KEY,
    PatientId int NOT NULL CONSTRAINT FK_NM_Patient REFERENCES dbo.Patients(Id),
    StudyType nvarchar(80) NOT NULL,
    Radiopharmaceutical nvarchar(60) NOT NULL,
    RecordedActivityMBq decimal(8,1) NULL,
    PlannedAt datetime2(0) NOT NULL,
    Status nvarchar(15) NOT NULL CONSTRAINT CK_NM_Status CHECK (Status IN (N'Planned',N'Injected',N'Imaged',N'Reported',N'Cancelled')),
    ResponsibleId int NOT NULL CONSTRAINT FK_NM_Resp REFERENCES dbo.Staff(Id),
    Note nvarchar(500) NULL);
GO
IF OBJECT_ID(N'dbo.PalliativeCarePlans','U') IS NULL
CREATE TABLE dbo.PalliativeCarePlans(
    Id int IDENTITY(1,1) NOT NULL CONSTRAINT PK_PalliativePlans PRIMARY KEY,
    PatientId int NOT NULL CONSTRAINT FK_Pal_Patient REFERENCES dbo.Patients(Id),
    DoctorId int NOT NULL CONSTRAINT FK_Pal_Doctor REFERENCES dbo.Staff(Id),
    Goals nvarchar(1000) NOT NULL,
    PainScore int NULL CONSTRAINT CK_Pal_Pain CHECK (PainScore BETWEEN 0 AND 10),
    FamilyMeetingAt datetime2(0) NULL,
    Status nvarchar(15) NOT NULL CONSTRAINT CK_Pal_Status CHECK (Status IN (N'Active',N'Reviewed',N'Closed')),
    ReviewDate date NOT NULL);
GO
IF OBJECT_ID(N'dbo.PathologySpecimens','U') IS NULL
CREATE TABLE dbo.PathologySpecimens(
    Id int IDENTITY(1,1) NOT NULL CONSTRAINT PK_PathologySpecimens PRIMARY KEY,
    SpecimenNo nvarchar(20) NOT NULL CONSTRAINT UQ_Path_No UNIQUE,
    PatientId int NOT NULL CONSTRAINT FK_Path_Patient REFERENCES dbo.Patients(Id),
    SurgeryId int NULL CONSTRAINT FK_Path_Surg REFERENCES dbo.Surgeries(Id),
    SpecimenType nvarchar(80) NOT NULL,
    ReceivedAt datetime2(0) NOT NULL,
    GrossDescription nvarchar(1000) NULL,
    Diagnosis nvarchar(1000) NULL,
    PathologistId int NULL CONSTRAINT FK_Path_Doc REFERENCES dbo.Staff(Id),
    Status nvarchar(15) NOT NULL CONSTRAINT CK_Path_Status CHECK (Status IN (N'Received',N'Grossing',N'Microscopy',N'Reported',N'Rejected')),
    ReportedAt datetime2(0) NULL);
GO
IF OBJECT_ID(N'dbo.BloodProducts','U') IS NULL
CREATE TABLE dbo.BloodProducts(
    Id int IDENTITY(1,1) NOT NULL CONSTRAINT PK_BloodProducts PRIMARY KEY,
    UnitNo nvarchar(20) NOT NULL CONSTRAINT UQ_Blood_No UNIQUE,
    ProductType nvarchar(20) NOT NULL CONSTRAINT CK_Blood_Type CHECK (ProductType IN (N'WholeBlood',N'RBC',N'Plasma',N'Platelet',N'Cryo')),
    BloodGroup nvarchar(5) NOT NULL CONSTRAINT CK_Blood_Group CHECK (BloodGroup IN (N'A+',N'A-',N'B+',N'B-',N'AB+',N'AB-',N'0+',N'0-')),
    VolumeMl int NOT NULL CONSTRAINT CK_Blood_Vol CHECK (VolumeMl BETWEEN 20 AND 600),
    CollectedAt date NOT NULL, ExpiresAt date NOT NULL,
    Status nvarchar(15) NOT NULL CONSTRAINT CK_Blood_Status CHECK (Status IN (N'Quarantine',N'Available',N'Reserved',N'Issued',N'Expired',N'Discarded')),
    ReservedForPatientId int NULL CONSTRAINT FK_Blood_Patient REFERENCES dbo.Patients(Id),
    -- Uyum (cross-match) kararı sistem tarafından verilmez; laboratuvar personelinin kaydettiği sonuç notudur.
    CrossmatchNote nvarchar(300) NULL,
    UpdatedAt datetime2(0) NULL,
    RowVer rowversion NOT NULL,
    CONSTRAINT CK_Blood_Exp CHECK (ExpiresAt > CollectedAt));
GO
IF OBJECT_ID(N'dbo.SterilizationBatches','U') IS NULL
CREATE TABLE dbo.SterilizationBatches(
    Id int IDENTITY(1,1) NOT NULL CONSTRAINT PK_SterilBatches PRIMARY KEY,
    BatchNo nvarchar(20) NOT NULL CONSTRAINT UQ_Steril_No UNIQUE,
    SetNames nvarchar(300) NOT NULL,
    Method nvarchar(20) NOT NULL CONSTRAINT CK_Steril_Method CHECK (Method IN (N'Steam',N'Plasma',N'EtO')),
    Autoclave nvarchar(20) NOT NULL,
    StartedAt datetime2(0) NULL, CompletedAt datetime2(0) NULL,
    IndicatorResult nvarchar(10) NULL CONSTRAINT CK_Steril_Ind CHECK (IndicatorResult IN (N'Pass',N'Fail')),
    Status nvarchar(15) NOT NULL CONSTRAINT CK_Steril_Status CHECK (Status IN (N'Washing',N'Packing',N'Sterilizing',N'Released',N'Recalled')),
    OperatorId int NOT NULL CONSTRAINT FK_Steril_Op REFERENCES dbo.Staff(Id),
    CONSTRAINT CK_Steril_Release CHECK (Status <> N'Released' OR IndicatorResult = N'Pass'));
GO

/* ---------- Finans ---------- */
IF OBJECT_ID(N'dbo.ServiceTariffs','U') IS NULL
CREATE TABLE dbo.ServiceTariffs(
    Id int IDENTITY(1,1) NOT NULL CONSTRAINT PK_ServiceTariffs PRIMARY KEY,
    Code nvarchar(20) NOT NULL CONSTRAINT UQ_Tariff_Code UNIQUE,
    NameTr nvarchar(150) NOT NULL, NameEn nvarchar(150) NOT NULL,
    Category nvarchar(30) NOT NULL,
    Price decimal(18,2) NOT NULL CONSTRAINT CK_Tariff_Price CHECK (Price >= 0),
    IsActive bit NOT NULL CONSTRAINT DF_Tariff_Active DEFAULT 1);
GO
IF OBJECT_ID(N'dbo.Invoices','U') IS NULL
CREATE TABLE dbo.Invoices(
    Id int IDENTITY(1,1) NOT NULL CONSTRAINT PK_Invoices PRIMARY KEY,
    InvoiceNo nvarchar(20) NOT NULL CONSTRAINT UQ_Inv_No UNIQUE,
    PatientId int NOT NULL CONSTRAINT FK_Inv_Patient REFERENCES dbo.Patients(Id),
    InstitutionId int NULL CONSTRAINT FK_Inv_Inst REFERENCES dbo.Institutions(Id),
    IssuedAt datetime2(0) NOT NULL CONSTRAINT DF_Inv_At DEFAULT SYSUTCDATETIME(),
    Total decimal(18,2) NOT NULL CONSTRAINT CK_Inv_Total CHECK (Total >= 0),
    InstitutionShare decimal(18,2) NOT NULL CONSTRAINT DF_Inv_IS DEFAULT 0,
    PatientShare decimal(18,2) NOT NULL,
    PaidAmount decimal(18,2) NOT NULL CONSTRAINT DF_Inv_Paid DEFAULT 0,
    Status nvarchar(15) NOT NULL CONSTRAINT DF_Inv_Status DEFAULT N'Open' CONSTRAINT CK_Inv_Status CHECK (Status IN (N'Open',N'PartiallyPaid',N'Paid',N'Cancelled',N'Refunded')),
    CancelReason nvarchar(300) NULL,
    CreatedBy int NULL,
    RowVer rowversion NOT NULL,
    CONSTRAINT CK_Inv_Shares CHECK (InstitutionShare >= 0 AND PatientShare >= 0 AND InstitutionShare + PatientShare = Total),
    CONSTRAINT CK_Inv_Paid CHECK (PaidAmount >= 0 AND PaidAmount <= Total),
    INDEX IX_Inv_Patient (PatientId, IssuedAt DESC),
    INDEX IX_Inv_Issued (IssuedAt));
GO
IF OBJECT_ID(N'dbo.InvoiceLines','U') IS NULL
CREATE TABLE dbo.InvoiceLines(
    Id int IDENTITY(1,1) NOT NULL CONSTRAINT PK_InvoiceLines PRIMARY KEY,
    InvoiceId int NOT NULL CONSTRAINT FK_IL_Inv REFERENCES dbo.Invoices(Id),
    TariffId int NULL CONSTRAINT FK_IL_Tariff REFERENCES dbo.ServiceTariffs(Id),
    Description nvarchar(200) NOT NULL,
    Quantity int NOT NULL CONSTRAINT CK_IL_Qty CHECK (Quantity > 0),
    UnitPrice decimal(18,2) NOT NULL CONSTRAINT CK_IL_Price CHECK (UnitPrice >= 0),
    LineTotal AS (CONVERT(decimal(18,2), Quantity * UnitPrice)) PERSISTED,
    RefType nvarchar(30) NULL, RefId int NULL);
GO
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'UX_IL_Ref')
    CREATE UNIQUE INDEX UX_IL_Ref ON dbo.InvoiceLines(RefType, RefId) WHERE RefType IS NOT NULL AND RefId IS NOT NULL;
GO
IF OBJECT_ID(N'dbo.Payments','U') IS NULL
CREATE TABLE dbo.Payments(
    Id int IDENTITY(1,1) NOT NULL CONSTRAINT PK_Payments PRIMARY KEY,
    InvoiceId int NOT NULL CONSTRAINT FK_Pay_Inv REFERENCES dbo.Invoices(Id),
    Amount decimal(18,2) NOT NULL CONSTRAINT CK_Pay_Amount CHECK (Amount <> 0),
    Method nvarchar(15) NOT NULL CONSTRAINT CK_Pay_Method CHECK (Method IN (N'Cash',N'Card',N'Transfer',N'Institution')),
    IsRefund bit NOT NULL CONSTRAINT DF_Pay_Refund DEFAULT 0,
    At datetime2(0) NOT NULL CONSTRAINT DF_Pay_At DEFAULT SYSUTCDATETIME(),
    ByUserId int NULL,
    Note nvarchar(300) NULL,
    IdempotencyKey uniqueidentifier NULL,
    INDEX IX_Pay_At (At));
GO
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'UX_Pay_Idem')
    CREATE UNIQUE INDEX UX_Pay_Idem ON dbo.Payments(IdempotencyKey) WHERE IdempotencyKey IS NOT NULL;
GO
IF OBJECT_ID(N'dbo.Budgets','U') IS NULL
CREATE TABLE dbo.Budgets(
    Id int IDENTITY(1,1) NOT NULL CONSTRAINT PK_Budgets PRIMARY KEY,
    OrgUnitId int NOT NULL CONSTRAINT FK_Budget_Org REFERENCES dbo.OrgUnits(Id),
    FiscalYear int NOT NULL,
    Amount decimal(18,2) NOT NULL CONSTRAINT CK_Budget_Amount CHECK (Amount >= 0),
    CONSTRAINT UQ_Budget UNIQUE (OrgUnitId, FiscalYear));
GO
IF OBJECT_ID(N'dbo.Expenses','U') IS NULL
CREATE TABLE dbo.Expenses(
    Id int IDENTITY(1,1) NOT NULL CONSTRAINT PK_Expenses PRIMARY KEY,
    OrgUnitId int NOT NULL CONSTRAINT FK_Exp_Org REFERENCES dbo.OrgUnits(Id),
    Category nvarchar(30) NOT NULL,
    Amount decimal(18,2) NOT NULL CONSTRAINT CK_Exp_Amount CHECK (Amount > 0),
    At datetime2(0) NOT NULL,
    Description nvarchar(300) NOT NULL,
    RefType nvarchar(30) NULL, RefId int NULL,
    Status nvarchar(15) NOT NULL CONSTRAINT DF_Exp_Status DEFAULT N'Approved' CONSTRAINT CK_Exp_Status CHECK (Status IN (N'Pending',N'Approved',N'Rejected')),
    CreatedBy int NULL,
    INDEX IX_Exp_At (At));
GO

/* ---------- Satın alma ---------- */
IF OBJECT_ID(N'dbo.Suppliers','U') IS NULL
CREATE TABLE dbo.Suppliers(
    Id int IDENTITY(1,1) NOT NULL CONSTRAINT PK_Suppliers PRIMARY KEY,
    Name nvarchar(150) NOT NULL CONSTRAINT UQ_Supplier_Name UNIQUE,
    TaxNo nvarchar(20) NOT NULL,
    Category nvarchar(40) NOT NULL,
    ContactName nvarchar(100) NULL, Phone nvarchar(30) NULL, Email nvarchar(150) NULL,
    City nvarchar(60) NULL,
    Rating int NULL CONSTRAINT CK_Supplier_Rating CHECK (Rating BETWEEN 1 AND 5),
    IsActive bit NOT NULL CONSTRAINT DF_Supplier_Active DEFAULT 1);
GO
IF OBJECT_ID(N'dbo.PurchaseRequests','U') IS NULL
CREATE TABLE dbo.PurchaseRequests(
    Id int IDENTITY(1,1) NOT NULL CONSTRAINT PK_PurchaseRequests PRIMARY KEY,
    RequestNo nvarchar(20) NOT NULL CONSTRAINT UQ_PRq_No UNIQUE,
    OrgUnitId int NOT NULL CONSTRAINT FK_PRq_Org REFERENCES dbo.OrgUnits(Id),
    RequestedBy int NOT NULL CONSTRAINT FK_PRq_By REFERENCES dbo.Users(Id),
    Priority nvarchar(10) NOT NULL CONSTRAINT CK_PRq_Prio CHECK (Priority IN (N'Low',N'Normal',N'High',N'Urgent')),
    Justification nvarchar(500) NOT NULL,
    Status nvarchar(20) NOT NULL CONSTRAINT DF_PRq_Status DEFAULT N'Submitted'
        CONSTRAINT CK_PRq_Status CHECK (Status IN (N'Draft',N'Submitted',N'DeptApproved',N'FinanceApproved',N'Rejected',N'Ordered',N'Closed',N'Cancelled')),
    EstimatedTotal decimal(18,2) NOT NULL CONSTRAINT DF_PRq_Total DEFAULT 0,
    CreatedAt datetime2(0) NOT NULL CONSTRAINT DF_PRq_At DEFAULT SYSUTCDATETIME(),
    DeptApprovedBy int NULL CONSTRAINT FK_PRq_DeptBy REFERENCES dbo.Users(Id), DeptApprovedAt datetime2(0) NULL,
    FinanceApprovedBy int NULL CONSTRAINT FK_PRq_FinBy REFERENCES dbo.Users(Id), FinanceApprovedAt datetime2(0) NULL,
    RejectedBy int NULL, RejectedAt datetime2(0) NULL, RejectReason nvarchar(300) NULL,
    RowVer rowversion NOT NULL,
    CONSTRAINT CK_PRq_Chain CHECK (
        (Status NOT IN (N'DeptApproved',N'FinanceApproved',N'Ordered',N'Closed') OR DeptApprovedAt IS NOT NULL) AND
        (Status NOT IN (N'FinanceApproved',N'Ordered',N'Closed') OR FinanceApprovedAt IS NOT NULL)));
GO
IF OBJECT_ID(N'dbo.PurchaseRequestLines','U') IS NULL
CREATE TABLE dbo.PurchaseRequestLines(
    Id int IDENTITY(1,1) NOT NULL CONSTRAINT PK_PurchaseRequestLines PRIMARY KEY,
    RequestId int NOT NULL CONSTRAINT FK_PRL_Req REFERENCES dbo.PurchaseRequests(Id),
    MaterialId int NOT NULL CONSTRAINT FK_PRL_Mat REFERENCES dbo.Materials(Id),
    Quantity int NOT NULL CONSTRAINT CK_PRL_Qty CHECK (Quantity > 0),
    EstimatedUnitPrice decimal(18,2) NOT NULL CONSTRAINT CK_PRL_Price CHECK (EstimatedUnitPrice >= 0),
    CONSTRAINT UQ_PRL UNIQUE (RequestId, MaterialId));
GO
IF OBJECT_ID(N'dbo.SupplierQuotes','U') IS NULL
CREATE TABLE dbo.SupplierQuotes(
    Id int IDENTITY(1,1) NOT NULL CONSTRAINT PK_SupplierQuotes PRIMARY KEY,
    RequestId int NOT NULL CONSTRAINT FK_SQ_Req REFERENCES dbo.PurchaseRequests(Id),
    SupplierId int NOT NULL CONSTRAINT FK_SQ_Supplier REFERENCES dbo.Suppliers(Id),
    TotalAmount decimal(18,2) NOT NULL CONSTRAINT CK_SQ_Total CHECK (TotalAmount >= 0),
    DeliveryDays int NOT NULL CONSTRAINT CK_SQ_Days CHECK (DeliveryDays BETWEEN 0 AND 365),
    ValidUntil date NOT NULL,
    IsSelected bit NOT NULL CONSTRAINT DF_SQ_Sel DEFAULT 0,
    ReceivedAt datetime2(0) NOT NULL CONSTRAINT DF_SQ_At DEFAULT SYSUTCDATETIME(),
    CONSTRAINT UQ_SQ UNIQUE (RequestId, SupplierId));
GO
IF OBJECT_ID(N'dbo.SupplierQuoteLines','U') IS NULL
CREATE TABLE dbo.SupplierQuoteLines(
    QuoteId int NOT NULL CONSTRAINT FK_SQL_Quote REFERENCES dbo.SupplierQuotes(Id),
    RequestLineId int NOT NULL CONSTRAINT FK_SQL_Line REFERENCES dbo.PurchaseRequestLines(Id),
    UnitPrice decimal(18,2) NOT NULL CONSTRAINT CK_SQL_Price CHECK (UnitPrice >= 0),
    CONSTRAINT PK_SupplierQuoteLines PRIMARY KEY (QuoteId, RequestLineId));
GO
IF OBJECT_ID(N'dbo.PurchaseOrders','U') IS NULL
CREATE TABLE dbo.PurchaseOrders(
    Id int IDENTITY(1,1) NOT NULL CONSTRAINT PK_PurchaseOrders PRIMARY KEY,
    OrderNo nvarchar(20) NOT NULL CONSTRAINT UQ_PO_No UNIQUE,
    RequestId int NULL CONSTRAINT FK_PO_Req REFERENCES dbo.PurchaseRequests(Id),
    SupplierId int NOT NULL CONSTRAINT FK_PO_Supplier REFERENCES dbo.Suppliers(Id),
    WarehouseId int NOT NULL CONSTRAINT FK_PO_WH REFERENCES dbo.Warehouses(Id),
    OrderedAt datetime2(0) NOT NULL CONSTRAINT DF_PO_At DEFAULT SYSUTCDATETIME(),
    OrderedBy int NOT NULL,
    Status nvarchar(20) NOT NULL CONSTRAINT DF_PO_Status DEFAULT N'Open' CONSTRAINT CK_PO_Status CHECK (Status IN (N'Open',N'PartiallyReceived',N'Received',N'Closed',N'Cancelled')),
    Total decimal(18,2) NOT NULL CONSTRAINT CK_PO_Total CHECK (Total >= 0),
    RowVer rowversion NOT NULL);
GO
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'UX_PO_Request')
    CREATE UNIQUE INDEX UX_PO_Request ON dbo.PurchaseOrders(RequestId) WHERE RequestId IS NOT NULL;
GO
IF OBJECT_ID(N'dbo.PurchaseOrderLines','U') IS NULL
CREATE TABLE dbo.PurchaseOrderLines(
    Id int IDENTITY(1,1) NOT NULL CONSTRAINT PK_PurchaseOrderLines PRIMARY KEY,
    OrderId int NOT NULL CONSTRAINT FK_POL_Order REFERENCES dbo.PurchaseOrders(Id),
    MaterialId int NOT NULL CONSTRAINT FK_POL_Mat REFERENCES dbo.Materials(Id),
    Quantity int NOT NULL CONSTRAINT CK_POL_Qty CHECK (Quantity > 0),
    UnitPrice decimal(18,2) NOT NULL CONSTRAINT CK_POL_Price CHECK (UnitPrice >= 0),
    ReceivedQty int NOT NULL CONSTRAINT DF_POL_Recv DEFAULT 0,
    CONSTRAINT CK_POL_Recv CHECK (ReceivedQty BETWEEN 0 AND Quantity),
    CONSTRAINT UQ_POL UNIQUE (OrderId, MaterialId));
GO
IF OBJECT_ID(N'dbo.GoodsReceipts','U') IS NULL
CREATE TABLE dbo.GoodsReceipts(
    Id int IDENTITY(1,1) NOT NULL CONSTRAINT PK_GoodsReceipts PRIMARY KEY,
    ReceiptNo nvarchar(20) NOT NULL CONSTRAINT UQ_GR_No UNIQUE,
    OrderId int NOT NULL CONSTRAINT FK_GR_Order REFERENCES dbo.PurchaseOrders(Id),
    DeliveryNoteNo nvarchar(30) NOT NULL,
    ReceivedAt datetime2(0) NOT NULL CONSTRAINT DF_GR_At DEFAULT SYSUTCDATETIME(),
    ReceivedBy int NOT NULL,
    Total decimal(18,2) NOT NULL,
    IdempotencyKey uniqueidentifier NOT NULL CONSTRAINT UQ_GR_Idem UNIQUE,
    CONSTRAINT UQ_GR_Delivery UNIQUE (OrderId, DeliveryNoteNo));
GO
IF OBJECT_ID(N'dbo.GoodsReceiptLines','U') IS NULL
CREATE TABLE dbo.GoodsReceiptLines(
    Id int IDENTITY(1,1) NOT NULL CONSTRAINT PK_GoodsReceiptLines PRIMARY KEY,
    ReceiptId int NOT NULL CONSTRAINT FK_GRL_Receipt REFERENCES dbo.GoodsReceipts(Id),
    OrderLineId int NOT NULL CONSTRAINT FK_GRL_Line REFERENCES dbo.PurchaseOrderLines(Id),
    Quantity int NOT NULL CONSTRAINT CK_GRL_Qty CHECK (Quantity > 0));
GO
IF OBJECT_ID(N'dbo.SupplierLedger','U') IS NULL
CREATE TABLE dbo.SupplierLedger(
    Id int IDENTITY(1,1) NOT NULL CONSTRAINT PK_SupplierLedger PRIMARY KEY,
    SupplierId int NOT NULL CONSTRAINT FK_SL_Supplier REFERENCES dbo.Suppliers(Id),
    EntryType nvarchar(15) NOT NULL CONSTRAINT CK_SL_Type CHECK (EntryType IN (N'Receipt',N'Payment',N'Return')),
    Amount decimal(18,2) NOT NULL CONSTRAINT CK_SL_Amount CHECK (Amount > 0),
    -- Borç (+) = Receipt, alacak (-) = Payment/Return; bakiye = SUM(Receipt) - SUM(Payment+Return)
    At datetime2(0) NOT NULL CONSTRAINT DF_SL_At DEFAULT SYSUTCDATETIME(),
    RefType nvarchar(30) NULL, RefId int NULL,
    Note nvarchar(300) NULL,
    INDEX IX_SL_Supplier (SupplierId, At));
GO

/* ---------- İnsan kaynakları ---------- */
IF OBJECT_ID(N'dbo.StaffDocuments','U') IS NULL
CREATE TABLE dbo.StaffDocuments(
    Id int IDENTITY(1,1) NOT NULL CONSTRAINT PK_StaffDocuments PRIMARY KEY,
    StaffId int NOT NULL CONSTRAINT FK_SD_Staff REFERENCES dbo.Staff(Id),
    FileId uniqueidentifier NOT NULL CONSTRAINT FK_SD_File REFERENCES dbo.StoredFiles(Id),
    DocType nvarchar(30) NOT NULL CONSTRAINT CK_SD_Type CHECK (DocType IN (N'Contract',N'Diploma',N'Certificate',N'Identity',N'Health',N'Other')),
    Title nvarchar(150) NOT NULL,
    ValidUntil date NULL,
    UploadedBy int NULL, UploadedAt datetime2(0) NOT NULL CONSTRAINT DF_SD_At DEFAULT SYSUTCDATETIME(),
    IsDeleted bit NOT NULL CONSTRAINT DF_SD_Del DEFAULT 0);
GO
IF OBJECT_ID(N'dbo.LeaveRequests','U') IS NULL
CREATE TABLE dbo.LeaveRequests(
    Id int IDENTITY(1,1) NOT NULL CONSTRAINT PK_LeaveRequests PRIMARY KEY,
    StaffId int NOT NULL CONSTRAINT FK_LR2_Staff REFERENCES dbo.Staff(Id),
    LeaveType nvarchar(15) NOT NULL CONSTRAINT CK_LR2_Type CHECK (LeaveType IN (N'Annual',N'Sick',N'Unpaid',N'Excuse',N'Maternity')),
    StartDate date NOT NULL, EndDate date NOT NULL,
    Days int NOT NULL CONSTRAINT CK_LR2_Days CHECK (Days > 0),
    Reason nvarchar(300) NULL,
    Status nvarchar(15) NOT NULL CONSTRAINT DF_LR2_Status DEFAULT N'Pending' CONSTRAINT CK_LR2_Status CHECK (Status IN (N'Pending',N'Approved',N'Rejected',N'Cancelled')),
    RequestedAt datetime2(0) NOT NULL CONSTRAINT DF_LR2_At DEFAULT SYSUTCDATETIME(),
    DecidedBy int NULL, DecidedAt datetime2(0) NULL, DecisionNote nvarchar(300) NULL,
    CONSTRAINT CK_LR2_Range CHECK (EndDate >= StartDate),
    INDEX IX_LR2_Staff (StaffId, StartDate));
GO
IF OBJECT_ID(N'dbo.Shifts','U') IS NULL
CREATE TABLE dbo.Shifts(
    Id int IDENTITY(1,1) NOT NULL CONSTRAINT PK_Shifts PRIMARY KEY,
    StaffId int NOT NULL CONSTRAINT FK_Shift_Staff REFERENCES dbo.Staff(Id),
    ShiftDate date NOT NULL,
    ShiftType nvarchar(10) NOT NULL CONSTRAINT CK_Shift_Type CHECK (ShiftType IN (N'Day',N'Evening',N'Night',N'OnCall')),
    StartTime time(0) NOT NULL, EndTime time(0) NOT NULL,
    OrgUnitId int NOT NULL CONSTRAINT FK_Shift_Org REFERENCES dbo.OrgUnits(Id),
    CheckIn datetime2(0) NULL, CheckOut datetime2(0) NULL,
    CONSTRAINT UQ_Shift UNIQUE (StaffId, ShiftDate, ShiftType));
GO
IF OBJECT_ID(N'dbo.HrEvents','U') IS NULL
CREATE TABLE dbo.HrEvents(
    Id int IDENTITY(1,1) NOT NULL CONSTRAINT PK_HrEvents PRIMARY KEY,
    StaffId int NOT NULL CONSTRAINT FK_HrE_Staff REFERENCES dbo.Staff(Id),
    EventType nvarchar(15) NOT NULL CONSTRAINT CK_HrE_Type CHECK (EventType IN (N'Onboarding',N'Offboarding',N'Transfer')),
    EffectiveDate date NOT NULL,
    Note nvarchar(500) NULL,
    TicketId int NULL,
    CreatedBy int NULL, CreatedAt datetime2(0) NOT NULL CONSTRAINT DF_HrE_At DEFAULT SYSUTCDATETIME());
GO

/* ---------- Bilgi teknolojileri ve talep yönetimi ---------- */
IF OBJECT_ID(N'dbo.ItAssets','U') IS NULL
CREATE TABLE dbo.ItAssets(
    Id int IDENTITY(1,1) NOT NULL CONSTRAINT PK_ItAssets PRIMARY KEY,
    AssetTag nvarchar(20) NOT NULL CONSTRAINT UQ_ITA_Tag UNIQUE,
    Category nvarchar(20) NOT NULL CONSTRAINT CK_ITA_Cat CHECK (Category IN (N'Desktop',N'Laptop',N'Monitor',N'Printer',N'Server',N'Switch',N'AccessPoint',N'Phone',N'Tablet',N'Scanner')),
    Brand nvarchar(40) NOT NULL, Model nvarchar(60) NOT NULL,
    SerialNo nvarchar(40) NOT NULL CONSTRAINT UQ_ITA_Serial UNIQUE,
    IpAddress nvarchar(40) NULL, MacAddress nvarchar(20) NULL,
    Location nvarchar(100) NOT NULL,
    PurchaseDate date NOT NULL, WarrantyEnd date NULL,
    Status nvarchar(15) NOT NULL CONSTRAINT CK_ITA_Status CHECK (Status IN (N'InStock',N'Assigned',N'InRepair',N'Retired')),
    AssignedStaffId int NULL CONSTRAINT FK_ITA_Staff REFERENCES dbo.Staff(Id),
    RowVer rowversion NOT NULL,
    CONSTRAINT CK_ITA_Assigned CHECK ((Status = N'Assigned' AND AssignedStaffId IS NOT NULL) OR (Status <> N'Assigned' AND AssignedStaffId IS NULL)));
GO
IF OBJECT_ID(N'dbo.AssetAssignments','U') IS NULL
CREATE TABLE dbo.AssetAssignments(
    Id int IDENTITY(1,1) NOT NULL CONSTRAINT PK_AssetAssignments PRIMARY KEY,
    AssetId int NOT NULL CONSTRAINT FK_AA_Asset REFERENCES dbo.ItAssets(Id),
    StaffId int NOT NULL CONSTRAINT FK_AA_Staff REFERENCES dbo.Staff(Id),
    AssignedAt datetime2(0) NOT NULL, ReturnedAt datetime2(0) NULL,
    AssignedBy int NULL, Note nvarchar(300) NULL);
GO
IF OBJECT_ID(N'dbo.SoftwareLicenses','U') IS NULL
CREATE TABLE dbo.SoftwareLicenses(
    Id int IDENTITY(1,1) NOT NULL CONSTRAINT PK_SoftwareLicenses PRIMARY KEY,
    Name nvarchar(100) NOT NULL, Vendor nvarchar(60) NOT NULL,
    Seats int NOT NULL CONSTRAINT CK_SL2_Seats CHECK (Seats > 0),
    SeatsUsed int NOT NULL CONSTRAINT CK_SL2_Used CHECK (SeatsUsed >= 0),
    ExpiresAt date NULL,
    CONSTRAINT CK_SL2_Cap CHECK (SeatsUsed <= Seats));
GO
IF OBJECT_ID(N'dbo.Tickets','U') IS NULL
CREATE TABLE dbo.Tickets(
    Id int IDENTITY(1,1) NOT NULL CONSTRAINT PK_Tickets PRIMARY KEY,
    TicketNo nvarchar(20) NOT NULL CONSTRAINT UQ_Ticket_No UNIQUE,
    Category nvarchar(20) NOT NULL CONSTRAINT CK_Ticket_Cat CHECK (Category IN (N'Computer',N'Account',N'Network',N'MedicalDevice',N'Material',N'Leave',N'Invoice',N'Warehouse',N'Facility',N'Onboarding',N'Offboarding',N'Other')),
    TargetOrgUnitId int NOT NULL CONSTRAINT FK_Ticket_Org REFERENCES dbo.OrgUnits(Id),
    Priority nvarchar(10) NOT NULL CONSTRAINT CK_Ticket_Prio CHECK (Priority IN (N'Low',N'Normal',N'High',N'Critical')),
    Status nvarchar(15) NOT NULL CONSTRAINT DF_Ticket_Status DEFAULT N'Open' CONSTRAINT CK_Ticket_Status CHECK (Status IN (N'Open',N'InProgress',N'WaitingApproval',N'Resolved',N'Closed',N'Cancelled')),
    Subject nvarchar(200) NOT NULL,
    Description nvarchar(2000) NOT NULL,
    RequesterUserId int NOT NULL CONSTRAINT FK_Ticket_Req REFERENCES dbo.Users(Id),
    AssigneeUserId int NULL CONSTRAINT FK_Ticket_Asg REFERENCES dbo.Users(Id),
    RelatedStaffId int NULL CONSTRAINT FK_Ticket_Staff REFERENCES dbo.Staff(Id),
    RelatedAssetId int NULL CONSTRAINT FK_Ticket_Asset REFERENCES dbo.ItAssets(Id),
    CreatedAt datetime2(0) NOT NULL CONSTRAINT DF_Ticket_At DEFAULT SYSUTCDATETIME(),
    DueAt datetime2(0) NOT NULL,
    ResolvedAt datetime2(0) NULL,
    Resolution nvarchar(1000) NULL,
    EscalationLevel int NOT NULL CONSTRAINT DF_Ticket_Esc DEFAULT 0,
    EscalatedAt datetime2(0) NULL,
    RowVer rowversion NOT NULL,
    INDEX IX_Ticket_Target (TargetOrgUnitId, Status),
    INDEX IX_Ticket_Created (CreatedAt));
GO
IF NOT EXISTS (SELECT 1 FROM sys.foreign_keys WHERE name = N'FK_HrE_Ticket')
    ALTER TABLE dbo.HrEvents ADD CONSTRAINT FK_HrE_Ticket FOREIGN KEY (TicketId) REFERENCES dbo.Tickets(Id);
GO
IF OBJECT_ID(N'dbo.TicketComments','U') IS NULL
CREATE TABLE dbo.TicketComments(
    Id int IDENTITY(1,1) NOT NULL CONSTRAINT PK_TicketComments PRIMARY KEY,
    TicketId int NOT NULL CONSTRAINT FK_TC_Ticket REFERENCES dbo.Tickets(Id),
    UserId int NOT NULL CONSTRAINT FK_TC_User REFERENCES dbo.Users(Id),
    Text nvarchar(2000) NOT NULL,
    FileId uniqueidentifier NULL CONSTRAINT FK_TC_File REFERENCES dbo.StoredFiles(Id),
    IsSystem bit NOT NULL CONSTRAINT DF_TC_Sys DEFAULT 0,
    At datetime2(0) NOT NULL CONSTRAINT DF_TC_At DEFAULT SYSUTCDATETIME());
GO

/* ---------- Biyomedikal / teknik ---------- */
IF OBJECT_ID(N'dbo.MedicalDevices','U') IS NULL
CREATE TABLE dbo.MedicalDevices(
    Id int IDENTITY(1,1) NOT NULL CONSTRAINT PK_MedicalDevices PRIMARY KEY,
    AssetTag nvarchar(20) NOT NULL CONSTRAINT UQ_MD_Tag UNIQUE,
    Name nvarchar(100) NOT NULL,
    Brand nvarchar(40) NOT NULL, Model nvarchar(60) NOT NULL,
    SerialNo nvarchar(40) NOT NULL CONSTRAINT UQ_MD_Serial UNIQUE,
    OrgUnitId int NOT NULL CONSTRAINT FK_MD_Org REFERENCES dbo.OrgUnits(Id),
    RiskClass nvarchar(5) NOT NULL CONSTRAINT CK_MD_Risk CHECK (RiskClass IN (N'I',N'IIa',N'IIb',N'III')),
    InstalledAt date NOT NULL, WarrantyEnd date NULL,
    LastCalibration date NULL, CalibrationIntervalDays int NOT NULL CONSTRAINT DF_MD_Int DEFAULT 365,
    NextCalibration AS (DATEADD(day, CalibrationIntervalDays, LastCalibration)),
    Status nvarchar(15) NOT NULL CONSTRAINT CK_MD_Status CHECK (Status IN (N'InService',N'Maintenance',N'Faulty',N'Retired')),
    ResponsibleStaffId int NULL CONSTRAINT FK_MD_Resp REFERENCES dbo.Staff(Id),
    RowVer rowversion NOT NULL);
GO
IF OBJECT_ID(N'dbo.DeviceMaintenance','U') IS NULL
CREATE TABLE dbo.DeviceMaintenance(
    Id int IDENTITY(1,1) NOT NULL CONSTRAINT PK_DeviceMaintenance PRIMARY KEY,
    DeviceId int NOT NULL CONSTRAINT FK_DM_Device REFERENCES dbo.MedicalDevices(Id),
    MaintenanceType nvarchar(15) NOT NULL CONSTRAINT CK_DM_Type CHECK (MaintenanceType IN (N'Preventive',N'Repair',N'Calibration')),
    PlannedAt date NOT NULL, CompletedAt datetime2(0) NULL,
    Description nvarchar(500) NOT NULL,
    Result nvarchar(500) NULL,
    Cost decimal(18,2) NULL CONSTRAINT CK_DM_Cost CHECK (Cost IS NULL OR Cost >= 0),
    TechnicianId int NULL CONSTRAINT FK_DM_Tech REFERENCES dbo.Staff(Id),
    Status nvarchar(15) NOT NULL CONSTRAINT CK_DM_Status CHECK (Status IN (N'Planned',N'InProgress',N'Completed',N'Cancelled')),
    TicketId int NULL CONSTRAINT FK_DM_Ticket REFERENCES dbo.Tickets(Id));
GO

/* ---------- Diğer idari birimler (her biri kendi iş alanı) ---------- */
IF OBJECT_ID(N'dbo.LegalContracts','U') IS NULL
CREATE TABLE dbo.LegalContracts(
    Id int IDENTITY(1,1) NOT NULL CONSTRAINT PK_LegalContracts PRIMARY KEY,
    ContractNo nvarchar(20) NOT NULL CONSTRAINT UQ_LC_No UNIQUE,
    Title nvarchar(200) NOT NULL,
    CounterParty nvarchar(150) NOT NULL,
    ContractType nvarchar(20) NOT NULL CONSTRAINT CK_LC_Type CHECK (ContractType IN (N'Supplier',N'Service',N'Lease',N'Employment',N'Insurance',N'Other')),
    StartDate date NOT NULL, EndDate date NULL,
    Amount decimal(18,2) NULL,
    Status nvarchar(15) NOT NULL CONSTRAINT CK_LC_Status CHECK (Status IN (N'Draft',N'InReview',N'Active',N'Expired',N'Terminated')),
    OwnerStaffId int NULL CONSTRAINT FK_LC_Owner REFERENCES dbo.Staff(Id),
    FileId uniqueidentifier NULL CONSTRAINT FK_LC_File REFERENCES dbo.StoredFiles(Id),
    Note nvarchar(500) NULL,
    CONSTRAINT CK_LC_Range CHECK (EndDate IS NULL OR EndDate >= StartDate));
GO
IF OBJECT_ID(N'dbo.SecurityIncidents','U') IS NULL
CREATE TABLE dbo.SecurityIncidents(
    Id int IDENTITY(1,1) NOT NULL CONSTRAINT PK_SecurityIncidents PRIMARY KEY,
    IncidentNo nvarchar(20) NOT NULL CONSTRAINT UQ_SI2_No UNIQUE,
    OccurredAt datetime2(0) NOT NULL,
    Location nvarchar(100) NOT NULL,
    IncidentType nvarchar(20) NOT NULL CONSTRAINT CK_SI2_Type CHECK (IncidentType IN (N'Theft',N'Violence',N'Access',N'Fire',N'Lost',N'Other')),
    Severity nvarchar(10) NOT NULL CONSTRAINT CK_SI2_Sev CHECK (Severity IN (N'Low',N'Medium',N'High')),
    Description nvarchar(1000) NOT NULL,
    Status nvarchar(15) NOT NULL CONSTRAINT CK_SI2_Status CHECK (Status IN (N'Open',N'Investigating',N'Closed')),
    ReportedBy int NULL CONSTRAINT FK_SI2_By REFERENCES dbo.Staff(Id),
    Resolution nvarchar(1000) NULL, ClosedAt datetime2(0) NULL);
GO
IF OBJECT_ID(N'dbo.CleaningTasks','U') IS NULL
CREATE TABLE dbo.CleaningTasks(
    Id int IDENTITY(1,1) NOT NULL CONSTRAINT PK_CleaningTasks PRIMARY KEY,
    Area nvarchar(100) NOT NULL,
    TaskType nvarchar(20) NOT NULL CONSTRAINT CK_CT_Type CHECK (TaskType IN (N'Routine',N'Terminal',N'Spill',N'BedTurnover')),
    PlannedAt datetime2(0) NOT NULL,
    AssignedStaffId int NOT NULL CONSTRAINT FK_CT_Staff REFERENCES dbo.Staff(Id),
    BedId int NULL CONSTRAINT FK_CT_Bed REFERENCES dbo.Beds(Id),
    Status nvarchar(15) NOT NULL CONSTRAINT CK_CT_Status CHECK (Status IN (N'Planned',N'Done',N'Verified',N'Missed')),
    CompletedAt datetime2(0) NULL, VerifiedBy int NULL CONSTRAINT FK_CT_Verifier REFERENCES dbo.Staff(Id));
GO
IF OBJECT_ID(N'dbo.CafeteriaMenus','U') IS NULL
CREATE TABLE dbo.CafeteriaMenus(
    Id int IDENTITY(1,1) NOT NULL CONSTRAINT PK_CafeteriaMenus PRIMARY KEY,
    MenuDate date NOT NULL,
    Meal nvarchar(10) NOT NULL CONSTRAINT CK_CM_Meal CHECK (Meal IN (N'Breakfast',N'Lunch',N'Dinner')),
    DietType nvarchar(15) NOT NULL CONSTRAINT CK_CM_Diet CHECK (DietType IN (N'Standard',N'Diabetic',N'LowSalt',N'Soft',N'Staff')),
    MenuTr nvarchar(400) NOT NULL, MenuEn nvarchar(400) NOT NULL,
    PlannedPortions int NOT NULL CONSTRAINT CK_CM_Plan CHECK (PlannedPortions >= 0),
    ServedPortions int NULL,
    Status nvarchar(15) NOT NULL CONSTRAINT CK_CM_Status CHECK (Status IN (N'Planned',N'Approved',N'Served')),
    CONSTRAINT UQ_CM UNIQUE (MenuDate, Meal, DietType));
GO
IF OBJECT_ID(N'dbo.QualityAudits','U') IS NULL
CREATE TABLE dbo.QualityAudits(
    Id int IDENTITY(1,1) NOT NULL CONSTRAINT PK_QualityAudits PRIMARY KEY,
    Title nvarchar(150) NOT NULL,
    Area nvarchar(100) NOT NULL,
    AuditDate date NOT NULL,
    AuditorStaffId int NOT NULL CONSTRAINT FK_QA_Auditor REFERENCES dbo.Staff(Id),
    Score int NULL CONSTRAINT CK_QA_Score CHECK (Score BETWEEN 0 AND 100),
    Status nvarchar(15) NOT NULL CONSTRAINT CK_QA_Status CHECK (Status IN (N'Planned',N'Completed',N'Closed')));
GO
IF OBJECT_ID(N'dbo.QualityActions','U') IS NULL
CREATE TABLE dbo.QualityActions(
    Id int IDENTITY(1,1) NOT NULL CONSTRAINT PK_QualityActions PRIMARY KEY,
    AuditId int NOT NULL CONSTRAINT FK_QAc_Audit REFERENCES dbo.QualityAudits(Id),
    Description nvarchar(500) NOT NULL,
    OwnerStaffId int NOT NULL CONSTRAINT FK_QAc_Owner REFERENCES dbo.Staff(Id),
    DueDate date NOT NULL,
    Status nvarchar(15) NOT NULL CONSTRAINT CK_QAc_Status CHECK (Status IN (N'Open',N'Done',N'Overdue',N'Cancelled')),
    ClosedAt datetime2(0) NULL);
GO
IF OBJECT_ID(N'dbo.PatientComplaints','U') IS NULL
CREATE TABLE dbo.PatientComplaints(
    Id int IDENTITY(1,1) NOT NULL CONSTRAINT PK_PatientComplaints PRIMARY KEY,
    ComplaintNo nvarchar(20) NOT NULL CONSTRAINT UQ_PCm_No UNIQUE,
    PatientId int NULL CONSTRAINT FK_PCm_Patient REFERENCES dbo.Patients(Id),
    Channel nvarchar(15) NOT NULL CONSTRAINT CK_PCm_Ch CHECK (Channel IN (N'Desk',N'Web',N'Phone',N'Form')),
    Subject nvarchar(200) NOT NULL,
    Description nvarchar(2000) NOT NULL,
    ReceivedAt datetime2(0) NOT NULL,
    Status nvarchar(15) NOT NULL CONSTRAINT CK_PCm_Status CHECK (Status IN (N'New',N'Investigating',N'Resolved',N'Closed')),
    AssignedStaffId int NULL CONSTRAINT FK_PCm_Staff REFERENCES dbo.Staff(Id),
    Resolution nvarchar(1000) NULL, ResolvedAt datetime2(0) NULL);
GO
IF OBJECT_ID(N'dbo.ManagementDecisions','U') IS NULL
CREATE TABLE dbo.ManagementDecisions(
    Id int IDENTITY(1,1) NOT NULL CONSTRAINT PK_ManagementDecisions PRIMARY KEY,
    DecisionNo nvarchar(20) NOT NULL CONSTRAINT UQ_MDc_No UNIQUE,
    OrgUnitId int NOT NULL CONSTRAINT FK_MDc_Org REFERENCES dbo.OrgUnits(Id),
    Title nvarchar(200) NOT NULL,
    Description nvarchar(2000) NOT NULL,
    DecisionDate date NOT NULL,
    OwnerStaffId int NOT NULL CONSTRAINT FK_MDc_Owner REFERENCES dbo.Staff(Id),
    DueDate date NULL,
    Status nvarchar(15) NOT NULL CONSTRAINT CK_MDc_Status CHECK (Status IN (N'Draft',N'Approved',N'InProgress',N'Completed',N'Cancelled')));
GO

/* ---------- Web sitesi / CMS / destek ---------- */
IF OBJECT_ID(N'dbo.WebPages','U') IS NULL
CREATE TABLE dbo.WebPages(
    Id int IDENTITY(1,1) NOT NULL CONSTRAINT PK_WebPages PRIMARY KEY,
    Slug nvarchar(80) NOT NULL CONSTRAINT UQ_WP_Slug UNIQUE CONSTRAINT CK_WP_Slug CHECK (Slug NOT LIKE N'%[^a-z0-9-]%'),
    Section nvarchar(20) NOT NULL CONSTRAINT CK_WP_Section CHECK (Section IN (N'Corporate',N'Visitor',N'Services',N'Legal',N'Home')),
    TitleTr nvarchar(150) NOT NULL, TitleEn nvarchar(150) NOT NULL,
    BodyTr nvarchar(max) NOT NULL, BodyEn nvarchar(max) NOT NULL,
    ImageId int NULL,
    Status nvarchar(15) NOT NULL CONSTRAINT CK_WP_Status CHECK (Status IN (N'Draft',N'Published',N'Withdrawn')),
    IsCore bit NOT NULL CONSTRAINT DF_WP_Core DEFAULT 0,
    SortOrder int NOT NULL CONSTRAINT DF_WP_Sort DEFAULT 0,
    Version int NOT NULL CONSTRAINT DF_WP_Ver DEFAULT 1,
    UpdatedAt datetime2(0) NOT NULL CONSTRAINT DF_WP_At DEFAULT SYSUTCDATETIME(),
    UpdatedBy int NULL,
    RowVer rowversion NOT NULL);
GO
IF OBJECT_ID(N'dbo.WebPageRevisions','U') IS NULL
CREATE TABLE dbo.WebPageRevisions(
    Id int IDENTITY(1,1) NOT NULL CONSTRAINT PK_WebPageRevisions PRIMARY KEY,
    PageId int NOT NULL CONSTRAINT FK_WPR_Page REFERENCES dbo.WebPages(Id),
    Version int NOT NULL,
    TitleTr nvarchar(150) NOT NULL, TitleEn nvarchar(150) NOT NULL,
    BodyTr nvarchar(max) NOT NULL, BodyEn nvarchar(max) NOT NULL,
    Status nvarchar(15) NOT NULL,
    SavedAt datetime2(0) NOT NULL CONSTRAINT DF_WPR_At DEFAULT SYSUTCDATETIME(), SavedBy int NULL,
    CONSTRAINT UQ_WPR UNIQUE (PageId, Version));
GO
IF OBJECT_ID(N'dbo.WebPosts','U') IS NULL
CREATE TABLE dbo.WebPosts(
    Id int IDENTITY(1,1) NOT NULL CONSTRAINT PK_WebPosts PRIMARY KEY,
    Kind nvarchar(15) NOT NULL CONSTRAINT CK_WPo_Kind CHECK (Kind IN (N'Announcement',N'Article')),
    Slug nvarchar(100) NOT NULL CONSTRAINT UQ_WPo_Slug UNIQUE CONSTRAINT CK_WPo_Slug CHECK (Slug NOT LIKE N'%[^a-z0-9-]%'),
    Category nvarchar(40) NULL,
    TitleTr nvarchar(200) NOT NULL, TitleEn nvarchar(200) NOT NULL,
    SummaryTr nvarchar(400) NOT NULL, SummaryEn nvarchar(400) NOT NULL,
    BodyTr nvarchar(max) NOT NULL, BodyEn nvarchar(max) NOT NULL,
    ImageId int NULL,
    Status nvarchar(15) NOT NULL CONSTRAINT CK_WPo_Status CHECK (Status IN (N'Draft',N'Published',N'Withdrawn')),
    PublishedAt datetime2(0) NULL,
    Version int NOT NULL CONSTRAINT DF_WPo_Ver DEFAULT 1,
    UpdatedAt datetime2(0) NOT NULL CONSTRAINT DF_WPo_At DEFAULT SYSUTCDATETIME(),
    UpdatedBy int NULL,
    INDEX IX_WPo_Kind (Kind, Status, PublishedAt DESC));
GO
IF OBJECT_ID(N'dbo.WebImages','U') IS NULL
CREATE TABLE dbo.WebImages(
    Id int IDENTITY(1,1) NOT NULL CONSTRAINT PK_WebImages PRIMARY KEY,
    FileName nvarchar(120) NOT NULL CONSTRAINT UQ_WI_File UNIQUE,
    Category nvarchar(20) NOT NULL CONSTRAINT CK_WI_Cat CHECK (Category IN (N'Hero',N'Portrait',N'Department',N'Article',N'Announcement',N'Logo',N'Campus',N'Other')),
    AltTr nvarchar(200) NOT NULL, AltEn nvarchar(200) NOT NULL,
    SourceNote nvarchar(300) NOT NULL,
    License nvarchar(100) NOT NULL,
    IsSynthetic bit NOT NULL,
    Width int NOT NULL, Height int NOT NULL,
    Sha256 varbinary(32) NOT NULL,
    UploadedAt datetime2(0) NOT NULL CONSTRAINT DF_WI_At DEFAULT SYSUTCDATETIME(),
    UploadedBy int NULL,
    IsActive bit NOT NULL CONSTRAINT DF_WI_Active DEFAULT 1);
GO
IF NOT EXISTS (SELECT 1 FROM sys.foreign_keys WHERE name = N'FK_WP_Image')
    ALTER TABLE dbo.WebPages ADD CONSTRAINT FK_WP_Image FOREIGN KEY (ImageId) REFERENCES dbo.WebImages(Id);
IF NOT EXISTS (SELECT 1 FROM sys.foreign_keys WHERE name = N'FK_WPo_Image')
    ALTER TABLE dbo.WebPosts ADD CONSTRAINT FK_WPo_Image FOREIGN KEY (ImageId) REFERENCES dbo.WebImages(Id);
GO
IF OBJECT_ID(N'dbo.WebMenuItems','U') IS NULL
CREATE TABLE dbo.WebMenuItems(
    Id int IDENTITY(1,1) NOT NULL CONSTRAINT PK_WebMenuItems PRIMARY KEY,
    ParentId int NULL CONSTRAINT FK_WMI_Parent REFERENCES dbo.WebMenuItems(Id),
    LabelTr nvarchar(60) NOT NULL, LabelEn nvarchar(60) NOT NULL,
    Url nvarchar(200) NOT NULL CONSTRAINT CK_WMI_Url CHECK (Url LIKE N'/%' AND Url NOT LIKE N'//%'),
    SortOrder int NOT NULL,
    IsActive bit NOT NULL CONSTRAINT DF_WMI_Active DEFAULT 1,
    IsCore bit NOT NULL CONSTRAINT DF_WMI_Core DEFAULT 0);
GO
IF OBJECT_ID(N'dbo.ContactMessages','U') IS NULL
CREATE TABLE dbo.ContactMessages(
    Id int IDENTITY(1,1) NOT NULL CONSTRAINT PK_ContactMessages PRIMARY KEY,
    Name nvarchar(100) NOT NULL, Email nvarchar(150) NOT NULL, Phone nvarchar(30) NULL,
    Subject nvarchar(150) NOT NULL, Message nvarchar(2000) NOT NULL,
    ReceivedAt datetime2(0) NOT NULL CONSTRAINT DF_CMsg_At DEFAULT SYSUTCDATETIME(),
    IpAddress nvarchar(64) NULL,
    Status nvarchar(15) NOT NULL CONSTRAINT DF_CMsg_Status DEFAULT N'New' CONSTRAINT CK_CMsg_Status CHECK (Status IN (N'New',N'Read',N'Answered',N'Archived')),
    HandledBy int NULL);
GO
-- İletişim formu ve "Sizi arayalım" talepleri aynı tabloda tutulur; ilgili birime yönlendirilir.
IF COL_LENGTH(N'dbo.ContactMessages', N'Kind') IS NULL
    ALTER TABLE dbo.ContactMessages ADD Kind nvarchar(10) NOT NULL CONSTRAINT DF_CMsg_Kind DEFAULT N'Contact' CONSTRAINT CK_CMsg_Kind CHECK (Kind IN (N'Contact',N'Callback'));
IF COL_LENGTH(N'dbo.ContactMessages', N'Department') IS NULL
    ALTER TABLE dbo.ContactMessages ADD Department nvarchar(20) NOT NULL CONSTRAINT DF_CMsg_Dept DEFAULT N'General'
        CONSTRAINT CK_CMsg_Dept CHECK (Department IN (N'General',N'Appointments',N'PatientServices',N'Billing',N'Medical',N'HumanResources'));
IF COL_LENGTH(N'dbo.ContactMessages', N'PreferredTime') IS NULL
    ALTER TABLE dbo.ContactMessages ADD PreferredTime nvarchar(40) NULL;
IF COL_LENGTH(N'dbo.ContactMessages', N'HandledAt') IS NULL
    ALTER TABLE dbo.ContactMessages ADD HandledAt datetime2(0) NULL;
IF COL_LENGTH(N'dbo.ContactMessages', N'StaffNote') IS NULL
    ALTER TABLE dbo.ContactMessages ADD StaffNote nvarchar(500) NULL;
GO
IF EXISTS (SELECT 1 FROM sys.columns WHERE object_id = OBJECT_ID(N'dbo.ContactMessages') AND name = N'Email' AND is_nullable = 0)
    ALTER TABLE dbo.ContactMessages ALTER COLUMN Email nvarchar(150) NULL;
GO

-- Kimlik türü: önceki sürümdeki değer T.C. kimlik (National) olarak güncellenir.
IF EXISTS (SELECT 1 FROM sys.check_constraints WHERE name = N'CK_Patients_IdType' AND definition NOT LIKE N'%National%')
BEGIN
    ALTER TABLE dbo.Patients DROP CONSTRAINT CK_Patients_IdType;
    IF EXISTS (SELECT 1 FROM sys.default_constraints WHERE name = N'DF_Patients_IdType') ALTER TABLE dbo.Patients DROP CONSTRAINT DF_Patients_IdType;
    EXEC(N'UPDATE dbo.Patients SET IdType = N''National'' WHERE IdType = N''Fictional''');
    ALTER TABLE dbo.Patients ADD CONSTRAINT DF_Patients_IdType DEFAULT N'National' FOR IdType;
    ALTER TABLE dbo.Patients ADD CONSTRAINT CK_Patients_IdType CHECK (IdType IN (N'National',N'Passport',N'Foreign',N'None'));
END
GO

/* ---------- Web randevu talepleri (girişsiz): personel hastayı arayıp onaylayınca randevu kesinleşir ---------- */
IF OBJECT_ID(N'dbo.AppointmentRequests','U') IS NULL
CREATE TABLE dbo.AppointmentRequests(
    Id int IDENTITY(1,1) NOT NULL CONSTRAINT PK_AppointmentRequests PRIMARY KEY,
    DoctorId int NOT NULL CONSTRAINT FK_AR_Doctor REFERENCES dbo.Staff(Id),
    SpecialtyId int NOT NULL CONSTRAINT FK_AR_Spec REFERENCES dbo.Specialties(Id),
    StartAt datetime2(0) NOT NULL, EndAt datetime2(0) NOT NULL,
    FullName nvarchar(120) NOT NULL, Phone nvarchar(30) NOT NULL, Note nvarchar(500) NULL,
    Status nvarchar(15) NOT NULL CONSTRAINT DF_AR_Status DEFAULT N'AwaitingCall'
        CONSTRAINT CK_AR_Status CHECK (Status IN (N'AwaitingCall',N'Confirmed',N'Rejected')),
    RequestedAt datetime2(0) NOT NULL CONSTRAINT DF_AR_At DEFAULT SYSUTCDATETIME(),
    IpAddress nvarchar(64) NULL,
    CallAttempts int NOT NULL CONSTRAINT DF_AR_Calls DEFAULT 0,
    LastCallAt datetime2(0) NULL,
    PatientId int NULL CONSTRAINT FK_AR_Patient REFERENCES dbo.Patients(Id),
    AppointmentId int NULL CONSTRAINT FK_AR_Appt REFERENCES dbo.Appointments(Id),
    HandledBy int NULL, HandledAt datetime2(0) NULL, HandlingNote nvarchar(300) NULL,
    RowVer rowversion NOT NULL,
    CONSTRAINT CK_AR_Range CHECK (EndAt > StartAt),
    INDEX IX_AR_Status (Status, RequestedAt));
GO
-- Arama bekleyen bir talep, saati başka bir talebe veya randevuya kapatır (aynı hekim ve saatte tek bekleyen talep).
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'UX_AR_DoctorSlot')
    CREATE UNIQUE INDEX UX_AR_DoctorSlot ON dbo.AppointmentRequests(DoctorId, StartAt) WHERE Status = N'AwaitingCall';
GO

/* ---------- Canlı sohbet (web ziyaretçisi ↔ personel, girişsiz) ---------- */
IF OBJECT_ID(N'dbo.WebChats','U') IS NULL
CREATE TABLE dbo.WebChats(
    Id int IDENTITY(1,1) NOT NULL CONSTRAINT PK_WebChats PRIMARY KEY,
    VisitorName nvarchar(100) NOT NULL, VisitorPhone nvarchar(30) NULL,
    Topic nvarchar(150) NOT NULL,
    TokenHash varbinary(32) NOT NULL,
    Status nvarchar(10) NOT NULL CONSTRAINT DF_WC_Status DEFAULT N'Open' CONSTRAINT CK_WC_Status CHECK (Status IN (N'Open',N'Assigned',N'Closed')),
    AssignedUserId int NULL CONSTRAINT FK_WC_Agent REFERENCES dbo.Users(Id),
    IpAddress nvarchar(64) NULL,
    CreatedAt datetime2(0) NOT NULL CONSTRAINT DF_WC_At DEFAULT SYSUTCDATETIME(),
    LastMessageAt datetime2(0) NOT NULL CONSTRAINT DF_WC_Last DEFAULT SYSUTCDATETIME(),
    ClosedAt datetime2(0) NULL,
    INDEX IX_WC_Status (Status, LastMessageAt DESC));
GO
IF OBJECT_ID(N'dbo.WebChatMessages','U') IS NULL
CREATE TABLE dbo.WebChatMessages(
    Id bigint IDENTITY(1,1) NOT NULL CONSTRAINT PK_WebChatMessages PRIMARY KEY,
    ChatId int NOT NULL CONSTRAINT FK_WCM_Chat REFERENCES dbo.WebChats(Id),
    SenderKind nvarchar(10) NOT NULL CONSTRAINT CK_WCM_Kind CHECK (SenderKind IN (N'Visitor',N'Staff')),
    StaffUserId int NULL CONSTRAINT FK_WCM_User REFERENCES dbo.Users(Id),
    Text nvarchar(2000) NOT NULL,
    At datetime2(3) NOT NULL CONSTRAINT DF_WCM_At DEFAULT SYSUTCDATETIME(),
    ReadAt datetime2(0) NULL,
    INDEX IX_WCM_Chat (ChatId, Id));
GO

-- Hasta hesapları kaldırıldı: önceki sürümden kalan hasta kullanıcıları pasifleştirilir (kayıtlar ve denetim izi korunur).
UPDATE dbo.Users SET IsActive = 0, DeactivatedAt = ISNULL(DeactivatedAt, SYSUTCDATETIME()) WHERE UserType = N'Patient' AND IsActive = 1;
GO

/* ---------- Yedekleme ve servis sağlığı ---------- */
IF OBJECT_ID(N'dbo.BackupHistory','U') IS NULL
CREATE TABLE dbo.BackupHistory(
    Id int IDENTITY(1,1) NOT NULL CONSTRAINT PK_BackupHistory PRIMARY KEY,
    StartedAt datetime2(0) NOT NULL, CompletedAt datetime2(0) NULL,
    Kind nvarchar(15) NOT NULL CONSTRAINT CK_BH_Kind CHECK (Kind IN (N'Manual',N'Scheduled')),
    ArchivePath nvarchar(400) NULL,
    SizeBytes bigint NULL,
    Sha256 nvarchar(64) NULL,
    Encrypted bit NOT NULL,
    Result nvarchar(10) NOT NULL CONSTRAINT CK_BH_Result CHECK (Result IN (N'Running',N'Success',N'Failed')),
    Detail nvarchar(1000) NULL,
    VerifiedAt datetime2(0) NULL, VerifyResult nvarchar(300) NULL,
    ByUserId int NULL);
GO
IF OBJECT_ID(N'dbo.HealthChecks','U') IS NULL
CREATE TABLE dbo.HealthChecks(
    Id bigint IDENTITY(1,1) NOT NULL CONSTRAINT PK_HealthChecks PRIMARY KEY,
    At datetime2(0) NOT NULL CONSTRAINT DF_HC_At DEFAULT SYSUTCDATETIME(),
    Component nvarchar(30) NOT NULL,
    Ok bit NOT NULL,
    LatencyMs int NULL,
    Detail nvarchar(300) NULL,
    INDEX IX_HC (Component, At DESC));
GO

/* ---------- Görünümler (raporlar ve panolar için) ---------- */
CREATE OR ALTER VIEW dbo.vSupplierBalances AS
SELECT s.Id AS SupplierId, s.Name,
       CAST(ISNULL(SUM(CASE WHEN l.EntryType = N'Receipt' THEN l.Amount ELSE -l.Amount END),0) AS decimal(18,2)) AS Balance
FROM dbo.Suppliers s LEFT JOIN dbo.SupplierLedger l ON l.SupplierId = s.Id
GROUP BY s.Id, s.Name;
GO
CREATE OR ALTER VIEW dbo.vMaterialStock AS
SELECT m.Id AS MaterialId, m.Code, m.Name, m.Category, m.Unit, m.CriticalLevel,
       ISNULL(SUM(si.Quantity),0) AS TotalQty
FROM dbo.Materials m LEFT JOIN dbo.StockItems si ON si.MaterialId = m.Id
GROUP BY m.Id, m.Code, m.Name, m.Category, m.Unit, m.CriticalLevel;
GO
CREATE OR ALTER VIEW dbo.vMedicationStock AS
SELECT md.Id AS MedicationId, md.Code, md.Name, md.Form, md.Strength, md.Unit, md.CriticalLevel,
       ISNULL(SUM(CASE WHEN l.ExpiryDate >= CAST(SYSUTCDATETIME() AS date) THEN l.Quantity END),0) AS UsableQty,
       ISNULL(SUM(CASE WHEN l.ExpiryDate <  CAST(SYSUTCDATETIME() AS date) THEN l.Quantity END),0) AS ExpiredQty,
       MIN(CASE WHEN l.Quantity > 0 AND l.ExpiryDate >= CAST(SYSUTCDATETIME() AS date) THEN l.ExpiryDate END) AS NearestExpiry
FROM dbo.Medications md LEFT JOIN dbo.MedicationLots l ON l.MedicationId = md.Id
GROUP BY md.Id, md.Code, md.Name, md.Form, md.Strength, md.Unit, md.CriticalLevel;
GO

/* ---------- Tetikleyiciler: radyoloji iş kuralı (görüntüsüz/raporsuz onay yok) ---------- */
CREATE OR ALTER TRIGGER dbo.TR_RadiologyOrders_ApproveGuard ON dbo.RadiologyOrders
AFTER INSERT, UPDATE AS
BEGIN
    SET NOCOUNT ON;
    IF EXISTS (
        SELECT 1 FROM inserted i
        WHERE i.Status IN (N'ImagesReady',N'Reporting',N'PendingApproval',N'Approved')
          AND NOT EXISTS (SELECT 1 FROM dbo.RadiologySeries s JOIN dbo.RadiologyImages im ON im.SeriesId = s.Id WHERE s.OrderId = i.Id))
    BEGIN
        RAISERROR(N'MEDORA: Görüntüsü olmayan radyoloji istemi bu duruma geçirilemez.', 16, 1);
        ROLLBACK TRANSACTION; RETURN;
    END
    IF EXISTS (
        SELECT 1 FROM inserted i
        WHERE i.Status = N'Approved'
          AND NOT EXISTS (SELECT 1 FROM dbo.RadiologyReports r WHERE r.OrderId = i.Id AND r.Status = N'Approved'))
    BEGIN
        RAISERROR(N'MEDORA: Onaylı rapor olmadan radyoloji istemi onaylanamaz.', 16, 1);
        ROLLBACK TRANSACTION; RETURN;
    END
END;
GO

IF NOT EXISTS (SELECT 1 FROM dbo.SchemaInfo)
    INSERT dbo.SchemaInfo(Id, SchemaVersion, DataMode) VALUES (1, 1, N'Empty');
GO

GO
IF OBJECT_ID(N'dbo.UserPermissionOverrides','U') IS NULL
CREATE TABLE dbo.UserPermissionOverrides(
 UserId int NOT NULL REFERENCES dbo.Users(Id), PermissionCode nvarchar(60) NOT NULL REFERENCES dbo.Permissions(Code),
 Allowed bit NOT NULL, ChangedBy int NOT NULL REFERENCES dbo.Users(Id), ChangedAt datetime2 NOT NULL DEFAULT SYSUTCDATETIME(),
 CONSTRAINT PK_UserPermissionOverrides PRIMARY KEY(UserId,PermissionCode));
GO
IF OBJECT_ID(N'dbo.PatientRemovalRequests','U') IS NULL
CREATE TABLE dbo.PatientRemovalRequests(
 Id int IDENTITY PRIMARY KEY, PatientId int NOT NULL REFERENCES dbo.Patients(Id), RequestedBy int NOT NULL REFERENCES dbo.Users(Id),
 Reason nvarchar(300) NOT NULL, Status nvarchar(20) NOT NULL DEFAULT N'Pending', RequestedAt datetime2 NOT NULL DEFAULT SYSUTCDATETIME(),
 DecidedBy int NULL REFERENCES dbo.Users(Id), DecidedAt datetime2 NULL);
GO
IF NOT EXISTS(SELECT 1 FROM sys.indexes WHERE name=N'UX_PatientRemoval_Pending' AND object_id=OBJECT_ID(N'dbo.PatientRemovalRequests'))
 CREATE UNIQUE INDEX UX_PatientRemoval_Pending ON dbo.PatientRemovalRequests(PatientId) WHERE Status=N'Pending';
GO

-- Restore consistent states for existing signed, explicitly linked examinations.
UPDATE a SET Status=N'Completed', UpdatedAt=SYSUTCDATETIME()
FROM dbo.Appointments a JOIN dbo.Examinations e ON e.AppointmentId=a.Id AND e.PatientId=a.PatientId AND e.DoctorId=a.DoctorId
WHERE e.Status=N'Signed' AND a.Status IN (N'Scheduled',N'CheckedIn',N'InExam');
UPDATE q SET Status=N'Done' FROM dbo.QueueTickets q JOIN dbo.Appointments a ON a.Id=q.AppointmentId
JOIN dbo.Examinations e ON e.AppointmentId=a.Id AND e.PatientId=a.PatientId AND e.DoctorId=a.DoctorId
WHERE e.Status=N'Signed' AND a.Status=N'Completed' AND q.Status IN (N'Waiting',N'Called',N'OnHold',N'InExam');
GO
IF COL_LENGTH(N'dbo.Tickets',N'ResolvedBy') IS NULL
 ALTER TABLE dbo.Tickets ADD ResolvedBy int NULL CONSTRAINT FK_Ticket_ResolvedBy REFERENCES dbo.Users(Id);
GO

IF COL_LENGTH(N'dbo.Expenses',N'DecidedBy') IS NULL
 ALTER TABLE dbo.Expenses ADD DecidedBy int NULL CONSTRAINT FK_Expense_DecidedBy REFERENCES dbo.Users(Id), DecidedAt datetime2(0) NULL;
GO

GO
IF OBJECT_ID(N'dbo.DoctorAssistants',N'U') IS NULL
CREATE TABLE dbo.DoctorAssistants(
 DoctorId int NOT NULL PRIMARY KEY REFERENCES dbo.Staff(Id),
 AssistantId int NOT NULL UNIQUE REFERENCES dbo.Staff(Id),
 CONSTRAINT CK_DoctorAssistants_Distinct CHECK(DoctorId<>AssistantId));
GO

/* Denetim B02: aynı hasta-yatış ilişkisi, geçmiş kayıtlar değiştirilmez. */
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE object_id=OBJECT_ID(N'dbo.Admissions') AND name=N'UX_Admissions_IdPatient')
    CREATE UNIQUE INDEX UX_Admissions_IdPatient ON dbo.Admissions(Id,PatientId);
GO
IF NOT EXISTS (SELECT 1 FROM sys.foreign_keys WHERE name=N'FK_MA_AdmissionPatient' AND parent_object_id=OBJECT_ID(N'dbo.MedicationAdministrations'))
BEGIN
    IF EXISTS (SELECT 1 FROM dbo.MedicationAdministrations m JOIN dbo.Admissions a ON a.Id=m.AdmissionId WHERE a.PatientId<>m.PatientId)
        ALTER TABLE dbo.MedicationAdministrations WITH NOCHECK ADD CONSTRAINT FK_MA_AdmissionPatient FOREIGN KEY(AdmissionId,PatientId) REFERENCES dbo.Admissions(Id,PatientId);
    ELSE
        ALTER TABLE dbo.MedicationAdministrations WITH CHECK ADD CONSTRAINT FK_MA_AdmissionPatient FOREIGN KEY(AdmissionId,PatientId) REFERENCES dbo.Admissions(Id,PatientId);
END;
GO
IF NOT EXISTS (SELECT 1 FROM sys.foreign_keys WHERE name=N'FK_NT_AdmissionPatient' AND parent_object_id=OBJECT_ID(N'dbo.NursingTasks'))
BEGIN
    IF EXISTS (SELECT 1 FROM dbo.NursingTasks m JOIN dbo.Admissions a ON a.Id=m.AdmissionId WHERE a.PatientId<>m.PatientId)
        ALTER TABLE dbo.NursingTasks WITH NOCHECK ADD CONSTRAINT FK_NT_AdmissionPatient FOREIGN KEY(AdmissionId,PatientId) REFERENCES dbo.Admissions(Id,PatientId);
    ELSE
        ALTER TABLE dbo.NursingTasks WITH CHECK ADD CONSTRAINT FK_NT_AdmissionPatient FOREIGN KEY(AdmissionId,PatientId) REFERENCES dbo.Admissions(Id,PatientId);
END;
GO
/* Denetim B03: ayrı düzeltme sürümü akışı kurulana dek onaylı sonuçların UPDATE/DELETE işlemlerini reddet. */
CREATE OR ALTER TRIGGER dbo.TR_LabResults_ApprovedImmutable ON dbo.LabResults AFTER UPDATE, DELETE AS
BEGIN
    SET NOCOUNT ON;
    IF EXISTS (SELECT 1 FROM deleted d JOIN dbo.LabOrders o ON o.Id=d.LabOrderId WHERE o.Status=N'Approved')
        THROW 51020, N'Onaylanmis laboratuvar sonucu degistirilemez.', 1;
END;
GO
