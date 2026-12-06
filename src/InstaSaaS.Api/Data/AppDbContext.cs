using InstaSaaS.Domain;
using Microsoft.EntityFrameworkCore;

namespace InstaSaaS.Infrastructure;

public interface ICurrentTenant { Guid? TenantId { get; } }   // filled from JWT claim "tid"

public class AppDbContext : DbContext
{
    private readonly ICurrentTenant _tenant;
    public AppDbContext(DbContextOptions<AppDbContext> options, ICurrentTenant tenant) : base(options) => _tenant = tenant;

    public DbSet<User> Users => Set<User>();
    public DbSet<Tenant> Tenants => Set<Tenant>();
    public DbSet<TenantMember> TenantMembers => Set<TenantMember>();
    public DbSet<TenantInvite> TenantInvites => Set<TenantInvite>();
    public DbSet<OtpCode> OtpCodes => Set<OtpCode>();
    public DbSet<Plan> Plans => Set<Plan>();
    public DbSet<Invoice> Invoices => Set<Invoice>();
    public DbSet<PaymentTransaction> Transactions => Set<PaymentTransaction>();
    public DbSet<InstagramAccount> InstagramAccounts => Set<InstagramAccount>();
    public DbSet<Automation> Automations => Set<Automation>();
    public DbSet<Response> Responses => Set<Response>();
    public DbSet<PendingFollowUp> PendingFollowUps => Set<PendingFollowUp>();
    public DbSet<LogEntry> Logs => Set<LogEntry>();
    public DbSet<ProcessedEvent> ProcessedEvents => Set<ProcessedEvent>();
    public DbSet<FollowCheck> FollowChecks => Set<FollowCheck>();
    public DbSet<ConnectSession> ConnectSessions => Set<ConnectSession>();
    public DbSet<MediaFile> MediaFiles => Set<MediaFile>();
    public DbSet<Ticket> Tickets => Set<Ticket>();
    public DbSet<TicketMessage> TicketMessages => Set<TicketMessage>();
    public DbSet<BoxActionResult> ActionResults => Set<BoxActionResult>();
    public DbSet<Conversation> Conversations => Set<Conversation>();
    public DbSet<InboxMessage> InboxMessages => Set<InboxMessage>();
    public DbSet<PageAccess> PageAccesses => Set<PageAccess>();
    public DbSet<DiscountCode> DiscountCodes => Set<DiscountCode>();
    public DbSet<TenantUsage> TenantUsages => Set<TenantUsage>();
    public DbSet<AdminAudit> AdminAudits => Set<AdminAudit>();
    public DbSet<QueuedEvent> QueuedEvents => Set<QueuedEvent>();
    public DbSet<PushDevice> PushDevices => Set<PushDevice>();
    public DbSet<CommentRecord> Comments => Set<CommentRecord>();
    public DbSet<AdminUser> AdminUsers => Set<AdminUser>();
    public DbSet<SystemSetting> SystemSettings => Set<SystemSetting>();
    public DbSet<SystemError> SystemErrors => Set<SystemError>();
    public DbSet<Notification> Notifications => Set<Notification>();
    public DbSet<NotificationRead> NotificationReads => Set<NotificationRead>();
    public DbSet<SubscriptionEvent> SubscriptionEvents => Set<SubscriptionEvent>();
    public DbSet<AuthLog> AuthLogs => Set<AuthLog>();

    protected override void OnModelCreating(ModelBuilder b)
    {
        // NOTE: keep this model provider-agnostic (no SQL Server column types) so the tests can run it on SQLite.
        b.Entity<User>(e => { e.Property(x => x.Phone).HasMaxLength(20); e.HasIndex(x => x.Phone).IsUnique(); });

        b.Entity<Tenant>(e =>
        {
            e.Property(x => x.Name).HasMaxLength(60);
            e.HasOne(x => x.Owner).WithMany().HasForeignKey(x => x.OwnerId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne(x => x.Plan).WithMany().HasForeignKey(x => x.PlanId).OnDelete(DeleteBehavior.SetNull);
        });

        b.Entity<TenantMember>(e =>
        {
            e.HasKey(x => new { x.TenantId, x.UserId });
            e.HasOne(x => x.Tenant).WithMany(t => t.Members).HasForeignKey(x => x.TenantId);
            e.HasOne(x => x.User).WithMany(u => u.Memberships).HasForeignKey(x => x.UserId).OnDelete(DeleteBehavior.Restrict);
        });

        b.Entity<TenantInvite>(e => { e.Property(x => x.Phone).HasMaxLength(20); e.HasIndex(x => new { x.TenantId, x.Phone }); e.HasIndex(x => x.Phone); });
        b.Entity<OtpCode>(e => { e.Property(x => x.Phone).HasMaxLength(20); e.Property(x => x.CodeHash).HasMaxLength(200); e.HasIndex(x => new { x.Phone, x.CreatedAt }); });

        b.Entity<Plan>(e => { e.Property(x => x.Name).HasMaxLength(100); e.Property(x => x.Description).HasMaxLength(500); });
        b.Entity<Invoice>(e => e.HasIndex(x => x.TenantId));
        b.Entity<PaymentTransaction>(e =>
        {
            e.Property(x => x.Gateway).HasMaxLength(50);
            e.Property(x => x.Authority).HasMaxLength(100);
            e.Property(x => x.RefId).HasMaxLength(100);
            e.HasIndex(x => x.Authority);
            e.HasOne<Invoice>().WithMany(i => i.Transactions).HasForeignKey(x => x.InvoiceId);
        });

        b.Entity<InstagramAccount>(e =>
        {
            e.Property(x => x.Username).HasMaxLength(100);
            e.Property(x => x.InstagramUserId).HasMaxLength(50);
            e.Property(x => x.ProfilePhotoUrl).HasMaxLength(2000);
            e.HasIndex(x => new { x.TenantId, x.Username }).IsUnique();
            e.HasIndex(x => x.BoxAccountId).IsUnique();
            e.HasOne<Tenant>().WithMany(t => t.Accounts).HasForeignKey(x => x.TenantId);
        });

        b.Entity<Automation>(e =>
        {
            e.Property(x => x.Keywords).HasMaxLength(2500);      // up to 20 keywords x 100 chars + separators
            e.Property(x => x.FollowUpText).HasMaxLength(1000);
            e.Property(x => x.PostIds).HasMaxLength(2500);
            e.Property(x => x.PublicReplyText).HasMaxLength(1000);
            e.Property(x => x.PublicReplyVariants).HasMaxLength(4000);
            e.Property(x => x.FollowNoticeText).HasMaxLength(1000);
            e.Property(x => x.FollowButtonText).HasMaxLength(40);
            e.HasOne(x => x.Account).WithMany(a => a.Automations).HasForeignKey(x => x.AccountId);
            e.HasIndex(x => new { x.AccountId, x.TriggerType, x.IsActive });
        });
        b.Entity<Response>(e => e.HasOne<Automation>().WithMany(a => a.Responses).HasForeignKey(x => x.AutomationId));

        b.Entity<PendingFollowUp>(e => { e.Property(x => x.IgUserId).HasMaxLength(100); e.HasIndex(x => new { x.FollowUpSent, x.Replied, x.DueAt }); });
        b.Entity<LogEntry>(e => { e.Property(x => x.EventType).HasMaxLength(50); e.Property(x => x.Status).HasMaxLength(30); e.HasIndex(x => new { x.AccountId, x.CreatedAt }); });

        b.Entity<ProcessedEvent>(e => { e.HasKey(x => x.Id); e.Property(x => x.Id).HasMaxLength(200); e.HasIndex(x => x.CreatedAt); });
        b.Entity<FollowCheck>(e =>
        {
            e.Property(x => x.SenderIgId).HasMaxLength(50);
            e.Property(x => x.SenderUsername).HasMaxLength(100);
            e.Property(x => x.CommentId).HasMaxLength(100);
            e.Property(x => x.Text).HasMaxLength(2200);
            e.HasIndex(x => new { x.AccountId, x.SenderIgId, x.Done, x.CreatedAt });
        });
        b.Entity<ConnectSession>();
        b.Entity<MediaFile>(e => { e.Property(x => x.StoredName).HasMaxLength(100); e.Property(x => x.OriginalName).HasMaxLength(200); e.Property(x => x.Kind).HasMaxLength(10); e.HasIndex(x => x.StoredName).IsUnique(); e.HasIndex(x => x.TenantId); });
        b.Entity<Ticket>(e => { e.Property(x => x.Subject).HasMaxLength(150); e.HasIndex(x => new { x.TenantId, x.UpdatedAt }); e.HasMany(x => x.Messages).WithOne().HasForeignKey(m => m.TicketId); });
        b.Entity<TicketMessage>(e => e.Property(x => x.Body).HasMaxLength(4000));
        b.Entity<BoxActionResult>(e => { e.Property(x => x.Kind).HasMaxLength(30); e.HasIndex(x => new { x.AccountId, x.Kind }).IsUnique(); });

        // Tenant isolation: global query filters. Webhook/background code has no tenant in context (TenantId == null,
        // so the filters let everything through) and must therefore scope by account/tenant explicitly.
        b.Entity<InstagramAccount>().HasQueryFilter(a => _tenant.TenantId == null || a.TenantId == _tenant.TenantId);
        b.Entity<Automation>().HasQueryFilter(a => _tenant.TenantId == null || a.Account.TenantId == _tenant.TenantId);
        b.Entity<Conversation>(e =>
        {
            e.HasOne(x => x.Account).WithMany().HasForeignKey(x => x.AccountId).OnDelete(DeleteBehavior.Cascade);
            e.Property(x => x.IgUserId).HasMaxLength(64);
            e.Property(x => x.Username).HasMaxLength(100);
            e.Property(x => x.ProfilePhotoUrl).HasMaxLength(2000);
            e.Property(x => x.LastPreview).HasMaxLength(200);
            e.HasIndex(x => new { x.AccountId, x.IgUserId }).IsUnique();
            e.HasIndex(x => new { x.AccountId, x.LastMessageAt });
            e.HasQueryFilter(c => _tenant.TenantId == null || c.Account.TenantId == _tenant.TenantId);
        });
        b.Entity<InboxMessage>(e =>
        {
            e.HasOne(x => x.Conversation).WithMany(c => c.Messages).HasForeignKey(x => x.ConversationId).OnDelete(DeleteBehavior.Cascade);
            e.Property(x => x.Kind).HasMaxLength(10);
            e.Property(x => x.Text).HasMaxLength(4000);
            e.Property(x => x.MediaUrl).HasMaxLength(2000);
            e.Property(x => x.StoryUrl).HasMaxLength(2000);
            e.Property(x => x.ExternalId).HasMaxLength(200);
            e.Property(x => x.Source).HasMaxLength(12);
            e.HasIndex(x => new { x.ConversationId, x.CreatedAt });
            e.HasIndex(x => new { x.ConversationId, x.ExternalId }).IsUnique().HasFilter("[ExternalId] IS NOT NULL");
            e.HasQueryFilter(m => _tenant.TenantId == null || m.Conversation.Account.TenantId == _tenant.TenantId);
        });
        b.Entity<AdminUser>(e => { e.HasKey(x => x.UserId); e.HasOne(x => x.User).WithMany().HasForeignKey(x => x.UserId).OnDelete(DeleteBehavior.Cascade); });
        b.Entity<SystemSetting>(e => { e.HasKey(x => x.Key); e.Property(x => x.Key).HasMaxLength(60); e.Property(x => x.Value).HasMaxLength(2000); });
        b.Entity<SystemError>(e => { e.Property(x => x.Message).HasMaxLength(1500); e.HasIndex(x => x.CreatedAt); e.HasIndex(x => new { x.Kind, x.State }); });
        b.Entity<Notification>(e => { e.Property(x => x.Title).HasMaxLength(150); e.Property(x => x.Body).HasMaxLength(2000); e.Property(x => x.Audience).HasMaxLength(10); e.HasIndex(x => x.CreatedAt); });
        b.Entity<NotificationRead>(e => e.HasKey(x => new { x.NotificationId, x.UserId }));
        b.Entity<SubscriptionEvent>(e => { e.Property(x => x.Action).HasMaxLength(20); e.Property(x => x.PlanName).HasMaxLength(60); e.Property(x => x.Source).HasMaxLength(10); e.Property(x => x.Note).HasMaxLength(300); e.Property(x => x.Reason).HasMaxLength(200); e.HasIndex(x => new { x.TenantId, x.CreatedAt }); });
        b.Entity<User>().Property(x => x.Name).HasMaxLength(80);
        b.Entity<AuthLog>(e => { e.Property(x => x.Phone).HasMaxLength(20); e.Property(x => x.Reason).HasMaxLength(100); e.Property(x => x.Ip).HasMaxLength(64); e.Property(x => x.UserAgent).HasMaxLength(300); e.HasIndex(x => x.CreatedAt); e.HasIndex(x => new { x.UserId, x.CreatedAt }); });
        b.Entity<User>().Property(x => x.BlockReason).HasMaxLength(300);
        b.Entity<AdminAudit>().Property(x => x.OldValue).HasMaxLength(1000);
        b.Entity<AdminAudit>().Property(x => x.NewValue).HasMaxLength(1000);
        b.Entity<DiscountCode>(e => { e.Property(x => x.Code).HasMaxLength(40); e.HasIndex(x => x.Code).IsUnique(); });
        b.Entity<TenantUsage>(e => { e.HasKey(x => new { x.TenantId, x.Period }); e.Property(x => x.Period).HasMaxLength(6); });
        b.Entity<AdminAudit>(e => { e.Property(x => x.Action).HasMaxLength(60); e.Property(x => x.Target).HasMaxLength(100); e.Property(x => x.Detail).HasMaxLength(2000); e.HasIndex(x => x.CreatedAt); });
        b.Entity<QueuedEvent>(e =>
        {
            e.Property(x => x.Kind).HasMaxLength(30);
            e.Property(x => x.Error).HasMaxLength(500);
            e.HasIndex(x => new { x.ProcessedAt, x.AvailableAt });
            e.HasIndex(x => new { x.Kind, x.AccountId, x.ProcessedAt });
        });
        b.Entity<PushDevice>(e =>
        {
            e.Property(x => x.Endpoint).HasMaxLength(450);      // 450 chars = 900 bytes: the SQL Server index key limit
            e.Property(x => x.P256dh).HasMaxLength(200);
            e.Property(x => x.Auth).HasMaxLength(100);
            e.HasIndex(x => x.Endpoint).IsUnique();
            e.HasIndex(x => x.UserId);
        });
        b.Entity<PageAccess>(e =>
        {
            e.HasOne(x => x.Account).WithMany().HasForeignKey(x => x.AccountId).OnDelete(DeleteBehavior.Cascade);
            e.Property(x => x.Name).HasMaxLength(60);
            e.Property(x => x.Phone).HasMaxLength(20);
            e.HasIndex(x => new { x.AccountId, x.Phone }).IsUnique();
            e.HasQueryFilter(x => _tenant.TenantId == null || x.Account.TenantId == _tenant.TenantId);
        });
        b.Entity<CommentRecord>(e =>
        {
            e.HasOne(x => x.Account).WithMany().HasForeignKey(x => x.AccountId).OnDelete(DeleteBehavior.Cascade);
            e.Property(x => x.MediaId).HasMaxLength(64);
            e.Property(x => x.CommentId).HasMaxLength(64);
            e.Property(x => x.FromId).HasMaxLength(64);
            e.Property(x => x.Username).HasMaxLength(100);
            e.Property(x => x.Text).HasMaxLength(2200);
            e.Property(x => x.AnsweredBy).HasMaxLength(12);
            e.HasIndex(x => new { x.AccountId, x.CommentId }).IsUnique();
            e.HasIndex(x => new { x.AccountId, x.MediaId, x.AnsweredAt });
            e.HasQueryFilter(x => _tenant.TenantId == null || x.Account.TenantId == _tenant.TenantId);
        });
        b.Entity<Invoice>().HasQueryFilter(i => _tenant.TenantId == null || i.TenantId == _tenant.TenantId);
    }
}
