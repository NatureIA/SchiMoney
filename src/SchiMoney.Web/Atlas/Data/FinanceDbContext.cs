using Atlas.Domain;
using Microsoft.EntityFrameworkCore;

namespace Atlas.Data;

public sealed class FinanceDbContext(DbContextOptions<FinanceDbContext> options) : DbContext(options)
{
    public DbSet<AtlasProfilePhoto> ProfilePhotos => Set<AtlasProfilePhoto>();
    public DbSet<PushDeviceSubscription> PushDevices => Set<PushDeviceSubscription>();
    public DbSet<AtlasUserNotification> Notifications => Set<AtlasUserNotification>();
    public DbSet<AtlasNotificationPreference> NotificationPreferences => Set<AtlasNotificationPreference>();
    public DbSet<RevenueEntry> Revenues => Set<RevenueEntry>();
    public DbSet<ExpenseEntry> Expenses => Set<ExpenseEntry>();
    public DbSet<RecurringRevenueSeries> RevenueSeries => Set<RecurringRevenueSeries>();
    public DbSet<RecurringExpenseSeries> ExpenseSeries => Set<RecurringExpenseSeries>();
    public DbSet<RevenueItem> RevenueItems => Set<RevenueItem>();
    public DbSet<FinancialGoal> Goals => Set<FinancialGoal>();
    public DbSet<AuditLog> Audits => Set<AuditLog>();
    public DbSet<SeriesRevision> Revisions => Set<SeriesRevision>();

    protected override void OnModelCreating(ModelBuilder b)
    {
        var profile=b.Entity<AtlasProfilePhoto>();
        profile.ToTable("AtlasProfilePhotos"); profile.HasKey(x=>x.UserId); profile.Property(x=>x.UserId).HasMaxLength(450); profile.Property(x=>x.Image).HasColumnType("varbinary(max)");
        var push=b.Entity<PushDeviceSubscription>();
        push.ToTable("AtlasPushSubscriptions"); push.HasKey(x=>x.Id);
        push.Property(x=>x.UserId).HasMaxLength(450);
        push.Property(x=>x.EndpointHash).HasMaxLength(64).IsUnicode(false);
        push.HasIndex(x=>x.EndpointHash).IsUnique();
        push.Property(x=>x.Endpoint).HasMaxLength(2048);
        push.Property(x=>x.P256dh).HasMaxLength(512);
        push.Property(x=>x.Auth).HasMaxLength(256);
        push.Property(x=>x.LastNotifiedDay).HasColumnType("date");
        push.Property(x=>x.LastNotifiedSlot).HasColumnType("int");
        push.HasIndex(x=>new{x.UserId,x.Active});
        push.Property(x=>x.LastFailureReason).HasMaxLength(160);

        var notification=b.Entity<AtlasUserNotification>();
        notification.ToTable("AtlasUserNotifications"); notification.HasKey(x=>x.Id);
        notification.Property(x=>x.UserId).HasMaxLength(450);
        notification.Property(x=>x.DedupeKey).HasMaxLength(160).IsUnicode(false);
        notification.Property(x=>x.Kind).HasMaxLength(40).IsUnicode(false);
        notification.Property(x=>x.Title).HasMaxLength(180);
        notification.Property(x=>x.Body).HasMaxLength(500);
        notification.Property(x=>x.Url).HasMaxLength(350);
        notification.HasIndex(x=>new{x.UserId,x.DedupeKey}).IsUnique();
        notification.HasIndex(x=>new{x.UserId,x.CreatedAtUtc});

        var preference=b.Entity<AtlasNotificationPreference>();
        preference.ToTable("AtlasNotificationPreferences"); preference.HasKey(x=>x.UserId);
        preference.Property(x=>x.UserId).HasMaxLength(450).ValueGeneratedNever();

        var r=b.Entity<RevenueEntry>(); r.ToTable("AtlasFinRevenueEntries"); r.HasKey(x=>x.Id);
        r.Property(x=>x.UserId).HasMaxLength(450);
        r.Property(x=>x.RevenueItemName).HasMaxLength(160); r.Property(x=>x.PaymentMethod).HasMaxLength(40);
        r.Property(x=>x.ReferenceName).HasMaxLength(160); r.Property(x=>x.Notes).HasMaxLength(1000);
        r.Property(x=>x.Amount).HasPrecision(18,2); r.Property(x=>x.Date).HasColumnType("date");
        r.Property(x=>x.ExpectedReceiptDate).HasColumnType("date"); r.Property(x=>x.ReceivedDate).HasColumnType("date");
        r.Property(x=>x.RecurringOccurrenceKey).HasMaxLength(7);
        r.HasIndex(x=>new{x.UserId,x.Date});
        r.HasIndex(x=>new{x.RecurringSeriesId,x.RecurringOccurrenceKey}).IsUnique().HasFilter("[RecurringSeriesId] IS NOT NULL");

        var e=b.Entity<ExpenseEntry>(); e.ToTable("AtlasFinExpenseEntries"); e.HasKey(x=>x.Id);
        e.Property(x=>x.UserId).HasMaxLength(450);
        e.Property(x=>x.Description).HasMaxLength(250); e.Property(x=>x.Category).HasMaxLength(100);
        e.Property(x=>x.ExpenseType).HasMaxLength(40); e.Property(x=>x.PaymentMethod).HasMaxLength(40);
        e.Property(x=>x.Notes).HasMaxLength(1000); e.Property(x=>x.Amount).HasPrecision(18,2);
        e.Property(x=>x.Date).HasColumnType("date"); e.Property(x=>x.DueDate).HasColumnType("date");
        e.Property(x=>x.OriginalReferenceDate).HasColumnType("date");
        e.Property(x=>x.RecurringOccurrenceKey).HasMaxLength(7);
        e.HasIndex(x=>new{x.UserId,x.Date}); e.HasIndex(x=>x.InstallmentGroupId);
        e.HasIndex(x=>new{x.RecurringSeriesId,x.RecurringOccurrenceKey}).IsUnique().HasFilter("[RecurringSeriesId] IS NOT NULL");

        var rs=b.Entity<RecurringRevenueSeries>(); rs.ToTable("AtlasFinRecurringRevenueSeries"); rs.HasKey(x=>x.Id);
        rs.Property(x=>x.UserId).HasMaxLength(450);
        rs.Property(x=>x.RevenueItemName).HasMaxLength(160); rs.Property(x=>x.PaymentMethod).HasMaxLength(40);
        rs.Property(x=>x.ReferenceName).HasMaxLength(160); rs.Property(x=>x.Notes).HasMaxLength(1000);
        rs.Property(x=>x.StartDate).HasColumnType("date"); rs.Property(x=>x.EndDate).HasColumnType("date");
        rs.Property(x=>x.ReceiptDay).HasColumnType("int"); rs.Property(x=>x.ReceiptMonthOffset).HasColumnType("int");
        rs.Property(x=>x.Amount).HasPrecision(18,2); rs.HasIndex(x=>new{x.UserId,x.Active});

        var es=b.Entity<RecurringExpenseSeries>(); es.ToTable("AtlasFinRecurringExpenseSeries"); es.HasKey(x=>x.Id);
        es.Property(x=>x.UserId).HasMaxLength(450);
        es.Property(x=>x.Description).HasMaxLength(250); es.Property(x=>x.Category).HasMaxLength(100);
        es.Property(x=>x.ExpenseType).HasMaxLength(40); es.Property(x=>x.PaymentMethod).HasMaxLength(40);
        es.Property(x=>x.Notes).HasMaxLength(1000); es.Property(x=>x.Amount).HasPrecision(18,2);
        es.Property(x=>x.StartDate).HasColumnType("date"); es.Property(x=>x.EndDate).HasColumnType("date");
        es.Property(x=>x.OriginalReferenceDate).HasColumnType("date");
        es.Property(x=>x.DueDay).HasColumnType("int"); es.Property(x=>x.DueMonthOffset).HasColumnType("int");
        es.HasIndex(x=>new{x.UserId,x.Active});

        var i=b.Entity<RevenueItem>(); i.ToTable("AtlasFinRevenueItems"); i.HasKey(x=>x.Id);
        i.Property(x=>x.UserId).HasMaxLength(450);
        i.Property(x=>x.Name).HasMaxLength(160); i.Property(x=>x.Price).HasPrecision(18,2);
        i.HasIndex(x=>new{x.UserId,x.Name}).IsUnique();

        var g=b.Entity<FinancialGoal>(); g.ToTable("AtlasFinGoals"); g.HasKey(x=>x.Id);
        g.Property(x=>x.UserId).HasMaxLength(450);
        g.Property(x=>x.Name).HasMaxLength(160); g.Property(x=>x.TargetAmount).HasPrecision(18,2);
        g.Property(x=>x.CurrentAmount).HasPrecision(18,2); g.Property(x=>x.Deadline).HasColumnType("date");
        g.HasIndex(x=>new{x.UserId,x.Deadline});

        var a=b.Entity<AuditLog>(); a.ToTable("AtlasFinAuditLog"); a.HasKey(x=>x.Id);
        a.Property(x=>x.UserId).HasMaxLength(450);
        a.Property(x=>x.Action).HasMaxLength(25); a.Property(x=>x.Entity).HasMaxLength(60);
        a.Property(x=>x.EntityId).HasMaxLength(70); a.HasIndex(x=>new{x.UserId,x.CreatedAt});

        var rev=b.Entity<SeriesRevision>(); rev.ToTable("AtlasFinSeriesRevisions"); rev.HasKey(x=>x.Id);
        rev.Property(x=>x.UserId).HasMaxLength(450);
        rev.Property(x=>x.Kind).HasMaxLength(10); rev.Property(x=>x.EffectiveMonth).HasColumnType("date");
        rev.HasIndex(x=>new{x.UserId,x.SeriesId,x.Kind,x.EffectiveMonth}).IsUnique();
    }
}
