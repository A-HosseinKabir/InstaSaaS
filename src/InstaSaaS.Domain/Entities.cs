// Domain entities (.NET 8, EF Core, SQL Server) - consolidated from phases 1-8 with all patches applied.
// Multi-tenant: every tenant-owned row carries TenantId (or reaches it via a parent).
namespace InstaSaaS.Domain;

public enum TenantRole { Owner = 1, Admin = 2, Viewer = 3, Delegate = 4 }   // Delegate: sees only the pages (and features) listed in PageAccess
public enum SubscriptionStatus { Trial = 0, Active = 1, Expired = 2, Cancelled = 3 }
public enum TriggerType { Comment = 1, Dm = 2 }
public enum MatchType { Exact = 1, Contains = 2 }
public enum MessageType { Text = 1, Image = 2, Button = 3, Audio = 4, Video = 5, Showcase = 6 }
public enum DmScope { AllMessages = 1, StoryReplyOnly = 2 }
public enum CommentScope { AllPosts = 1, SpecificPosts = 2, Live = 3 }
[Flags] public enum ReplyChannel { Comment = 1, Dm = 2 }
public enum InvoiceStatus { Pending = 0, Paid = 1, Failed = 2 }
public enum TicketStatus { Open = 0, Answered = 1, Closed = 2, InReview = 3 }

public class User
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public string? BlockReason { get; set; }                // why the admin blocked this account (shown to staff only)
    public bool IsBlocked { get; set; }                     // set by the admin ("blocked" / "disabled" are the same switch): login and every request are refused
    public string? Name { get; set; }                       // optional display name, edited by the admin
    public DateTime? LastActiveAt { get; set; }             // last login / authenticated activity (updated at most every few minutes)
    public string Phone { get; set; } = default!;          // normalized 09xxxxxxxxx
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    public ICollection<TenantMember> Memberships { get; set; } = new List<TenantMember>();
}

public class Tenant
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public string? Name { get; set; }                       // display label for the tenant switcher
    public Guid OwnerId { get; set; }
    public User Owner { get; set; } = default!;
    public Guid? PlanId { get; set; }
    public Plan? Plan { get; set; }
    public SubscriptionStatus SubscriptionStatus { get; set; } = SubscriptionStatus.Trial;
    public DateTime? ExpireDate { get; set; }
    public string? PlanSnapshot { get; set; }               // plan terms frozen at the last purchase/grant (JSON); limits come from here, not from later plan edits
    public ICollection<TenantMember> Members { get; set; } = new List<TenantMember>();
    public ICollection<InstagramAccount> Accounts { get; set; } = new List<InstagramAccount>();
}

// Role lives HERE (per tenant), not on users: one phone can be Owner of one tenant and Viewer of another.
public class TenantMember
{
    public Guid TenantId { get; set; }
    public Tenant Tenant { get; set; } = default!;
    public Guid UserId { get; set; }
    public User User { get; set; } = default!;
    public TenantRole Role { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
}

// Invite by phone. Accepted explicitly by the invited user (never automatically).
public class TenantInvite
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid TenantId { get; set; }
    public string Phone { get; set; } = default!;
    public TenantRole Role { get; set; }
    public DateTime ExpiresAt { get; set; }
    public DateTime? AcceptedAt { get; set; }
}

public class OtpCode
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public string Phone { get; set; } = default!;
    public string CodeHash { get; set; } = default!;       // never store the raw code
    public DateTime ExpiresAt { get; set; }
    public int Attempts { get; set; }
    public bool Used { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
}

public class Plan
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public string Name { get; set; } = default!;
    public long PriceRial { get; set; }
    public int DurationDays { get; set; }
    public int MaxInstagramAccounts { get; set; }
    public int MaxAutomations { get; set; }                // ACTIVE automations allowed at the same time
    public int MaxTeamMembers { get; set; } = 10;          // members + pending invites a tenant may have (page delegates are not counted)
    public bool IsActive { get; set; } = true;
    public string? Description { get; set; }
    public int? MaxRepliesPerMonth { get; set; }           // automatic replies per calendar month (UTC); null = unlimited
    public PlanFeatures Features { get; set; } = PlanFeatures.All;
    public int DiscountPercent { get; set; }               // 0-100, applied to PriceRial
    public DateTime? DiscountEndsAt { get; set; }          // null = no end date
    public bool IsTrialPlan { get; set; }                  // its limits apply to tenants on the free trial / without a plan (only one plan has this)
    public bool IsPublic { get; set; } = true;             // false = hidden from the pricing page, only the super admin can assign it
    public int SortOrder { get; set; }
}

// Features a plan can switch on or off.
[Flags] public enum PlanFeatures { None = 0, Inbox = 1, UnansweredComments = 2, PageAccess = 4, FollowGate = 8, StoryReply = 16, Showcase = 32, All = 63 }

// Coupon code typed at checkout. Either Percent or AmountRial (fixed) is used; applied after the plan's own discount.
public class DiscountCode
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public string Code { get; set; } = default!;           // stored upper-case
    public int Percent { get; set; }
    public long AmountRial { get; set; }
    public int? MaxUses { get; set; }
    public int UsedCount { get; set; }                     // counted when the payment succeeds
    public DateTime? ExpiresAt { get; set; }
    public Guid? PlanId { get; set; }                      // null = valid for every plan
    public int? MaxUsesPerTenant { get; set; }             // null = no per-customer limit (counted on paid invoices)
    public long MinAmountRial { get; set; }                // minimum price after the plan discount; 0 = no minimum
    public bool IsActive { get; set; } = true;
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
}

// Automatic replies sent by a tenant in one month ("yyyyMM"), for the plan's reply limit.
public class TenantUsage
{
    public Guid TenantId { get; set; }
    public string Period { get; set; } = default!;
    public int Replies { get; set; }
}

// What the super admin did (who, what, to whom).
public class AdminAudit
{
    public long Id { get; set; }
    public Guid AdminUserId { get; set; }
    public string Action { get; set; } = default!;
    public string Target { get; set; } = "";
    public string? Detail { get; set; }
    public string? OldValue { get; set; }
    public string? NewValue { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
}

public class Invoice
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid TenantId { get; set; }
    public Guid PlanId { get; set; }
    public long AmountRial { get; set; }                   // what the customer pays (after discounts)
    public long OriginalAmountRial { get; set; }           // plan price before any discount
    public long DiscountRial { get; set; }
    public Guid? DiscountCodeId { get; set; }
    public string? PlanSnapshot { get; set; }              // JSON of the plan (name, price, days, limits, features) as it was at purchase
    public InvoiceStatus Status { get; set; } = InvoiceStatus.Pending;
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    public ICollection<PaymentTransaction> Transactions { get; set; } = new List<PaymentTransaction>();
}

public class PaymentTransaction
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid InvoiceId { get; set; }
    public string Gateway { get; set; } = default!;
    public string? Authority { get; set; }                 // gateway trackId
    public string? RefId { get; set; }                     // gateway reference after verify
    public string? Response { get; set; }                  // raw JSON of the last gateway answer (verify), for the admin's transaction details
    public bool Success { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
}

// A customer's Instagram page connected through BoxAPI's official login link.
// We store NO Instagram credentials/tokens: BoxAPI holds the access, we only keep its account_id.
public class InstagramAccount
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid TenantId { get; set; }
    public Guid BoxAccountId { get; set; }                 // BoxAPI account_id (unique)
    public string InstagramUserId { get; set; } = default!;
    public string Username { get; set; } = default!;
    public bool IsActive { get; set; } = true;
    public DateTime? ExpiresAt { get; set; }               // after expiry the user must log in again
    public string? ProfilePhotoUrl { get; set; }           // from BoxAPI's account list ("profile_photo")
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;   // when the page was connected
    public bool AutomationPaused { get; set; }             // admin switch: no automatic reply is sent for this page (messages are still stored)
    public bool SendSeen { get; set; }                     // inbox: false = "ghost mode" (default): opening a thread never marks it seen in Instagram
    public ICollection<Automation> Automations { get; set; } = new List<Automation>();
}

public class Automation
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid AccountId { get; set; }
    public InstagramAccount Account { get; set; } = default!;
    public TriggerType TriggerType { get; set; }
    public string Keywords { get; set; } = default!;       // comma-separated, normalized
    public MatchType MatchType { get; set; }
    public int Priority { get; set; }                      // lower = checked first
    public int? FollowUpAfterHours { get; set; }           // null = no follow-up
    public string? FollowUpText { get; set; }
    public bool IsActive { get; set; } = true;
    public bool AdminPaused { get; set; }                  // admin switch for this single automation (the owner cannot undo it)

    // --- trigger scope ---
    public DmScope DmScope { get; set; } = DmScope.AllMessages;               // DM: every message, or only replies to a story
    public CommentScope CommentScope { get; set; } = CommentScope.AllPosts;   // comment: all posts / chosen posts / live
    public string PostIds { get; set; } = "";                                 // comma-separated media ids for SpecificPosts
    public bool MatchAll { get; set; }                                        // true = react to ANY text, keywords not needed

    // --- comment automations: where to answer ---
    public ReplyChannel ReplyChannel { get; set; } = ReplyChannel.Dm;         // public comment reply, DM, or both
    public string? PublicReplyText { get; set; }                              // one text-only public reply
    public string? PublicReplyVariants { get; set; }                          // JSON array of extra public reply texts; one of all texts is picked at random (anti-spam)

    // --- follow-gate (a separate step, applied before the DM messages) ---
    public bool RequireFollow { get; set; }
    public string? FollowNoticeText { get; set; }                             // null = default text
    public string? FollowButtonText { get; set; }                             // null = default button label

    public ICollection<Response> Responses { get; set; } = new List<Response>();
}

public class Response
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid AutomationId { get; set; }
    public MessageType MessageType { get; set; }
    public string Content { get; set; } = default!;        // text, image URL, or button JSON
    public bool RequireFollow { get; set; }                // follow-gating
    public int SortOrder { get; set; }
}

// Conversations awaiting a user reply, for the follow-up worker.
public class PendingFollowUp
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid AccountId { get; set; }
    public Guid AutomationId { get; set; }
    public string IgUserId { get; set; } = default!;
    public DateTime SentAt { get; set; }
    public DateTime DueAt { get; set; }
    public bool Replied { get; set; }
    public bool FollowUpSent { get; set; }
    public int Attempts { get; set; }
}

public class LogEntry
{
    public long Id { get; set; }
    public Guid AccountId { get; set; }
    public string EventType { get; set; } = default!;
    public string Status { get; set; } = default!;
    public string? ErrorMessage { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
}

// Webhook idempotency (providers retry): key = "{accountId}:{externalEventId}"
public class ProcessedEvent
{
    public string Id { get; set; } = default!;
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
}

// BoxAPI's follow_status is ASYNC (result comes by webhook), so a half-finished conversation is persisted and resumed.
public class FollowCheck
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid AccountId { get; set; }
    public Guid AutomationId { get; set; }
    public string SenderIgId { get; set; } = default!;
    public string SenderUsername { get; set; } = "";
    public TriggerType EventType { get; set; }
    public string? CommentId { get; set; }
    public string Text { get; set; } = "";
    public int ResumeFromSort { get; set; }                // SortOrder of the first response that required follow
    public bool FirstSent { get; set; }                    // was the conversation already opened (private reply used)?
    public bool Done { get; set; }
    public bool WasNotFollowing { get; set; }              // the user was told to follow first
    public bool Converted { get; set; }                    // ...and then followed and got the messages (a follower we won)
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
}

// Links a dashboard user to the Instagram login flow (id is sent to BoxAPI and returned unchanged on redirect).
public class ConnectSession
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid TenantId { get; set; }
    public Guid UserId { get; set; }
    public bool Completed { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
}

// A file the customer uploaded (image / audio / video) and that we host ourselves. Only these URLs are accepted in messages.
public class MediaFile
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid TenantId { get; set; }
    public string StoredName { get; set; } = default!;     // "<guid>.<ext>" on disk and in the public URL
    public string OriginalName { get; set; } = "";
    public string Kind { get; set; } = default!;           // image | audio | video
    public long SizeBytes { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
}

// Latest answer of an ASYNC BoxAPI action (list_posts, get_profile): the HTTP call only returns 202, the data arrives by webhook.
public class BoxActionResult
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid AccountId { get; set; }                    // our InstagramAccount.Id
    public string Kind { get; set; } = default!;           // list_posts | get_profile
    public bool Success { get; set; }
    public string? ResultJson { get; set; }
    public string? ErrorJson { get; set; }
    public DateTime UpdatedAt { get; set; } = DateTime.UtcNow;
}

// Support tickets (customer <-> our team). Staff replies are written with FromStaff = true (no admin UI yet).
public class Ticket
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid TenantId { get; set; }
    public Guid UserId { get; set; }
    public string Subject { get; set; } = default!;
    public TicketStatus Status { get; set; } = TicketStatus.Open;
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    public DateTime UpdatedAt { get; set; } = DateTime.UtcNow;
    public ICollection<TicketMessage> Messages { get; set; } = new List<TicketMessage>();
}

public class TicketMessage
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid TicketId { get; set; }
    public bool FromStaff { get; set; }
    public string Body { get; set; } = default!;
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
}


// ---------- Direct-message inbox ("ghost" mode: we only store what the webhooks tell us and NEVER send a seen marker) ----------
public enum MessageDirection { In = 1, Out = 2 }

[Flags]
public enum ConversationLabels { None = 0, AwaitingPayment = 1, Purchased = 2, NeedsFollowUp = 4, Important = 8 }

public class Conversation
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid AccountId { get; set; }
    public InstagramAccount Account { get; set; } = default!;
    public string IgUserId { get; set; } = default!;          // the customer (Instagram-scoped id)
    public string Username { get; set; } = "";
    public string? ProfilePhotoUrl { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    public DateTime LastMessageAt { get; set; } = DateTime.UtcNow;
    public DateTime? LastInboundAt { get; set; }               // the 24h reply window starts from here
    public MessageDirection LastDirection { get; set; }       // In = the customer wrote last = "unanswered"
    public string LastPreview { get; set; } = "";
    public int UnreadCount { get; set; }                       // OUR dashboard's read state; unrelated to Instagram's "seen"
    public bool IsStarred { get; set; }
    public bool IsPinned { get; set; }
    public DateTime? SeenAt { get; set; }                      // last time we told Instagram the customer's messages were seen (ghost mode off only)
    public ConversationLabels Labels { get; set; }
    public ICollection<InboxMessage> Messages { get; set; } = new List<InboxMessage>();
}

public class InboxMessage
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid ConversationId { get; set; }
    public Conversation Conversation { get; set; } = default!;
    public MessageDirection Direction { get; set; }
    public string Kind { get; set; } = "text";                 // text | image | video | audio | other
    public string? Text { get; set; }
    public string? StoryUrl { get; set; }                // customer message that replied to one of our stories: preview link ("" = story reply without preview)
    public string? MediaUrl { get; set; }
    public string? ExternalId { get; set; }                    // Instagram message id (mid) or webhook event id: de-duplication
    public string Source { get; set; } = "customer";          // customer | manual | automation | instagram
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
}

// What a page delegate may use on ONE connected page. The delegate joins the tenant as role Delegate (after accepting the SMS invite)
// and is matched to these rows by phone number.
[Flags] public enum PagePerms { None = 0, DmAutomations = 1, CommentAutomations = 2, Inbox = 4, UnansweredComments = 8, All = 15 }

public class PageAccess
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid AccountId { get; set; }
    public InstagramAccount Account { get; set; } = default!;
    public string Name { get; set; } = default!;
    public string Phone { get; set; } = default!;          // normalized 09xxxxxxxxx
    public PagePerms Perms { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
}

// Every comment we receive by webhook (BoxAPI has no "list comments" action, so only comments that arrive while the app is connected are known).
public class CommentRecord
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid AccountId { get; set; }
    public InstagramAccount Account { get; set; } = default!;
    public string MediaId { get; set; } = "";              // the post/reel/live the comment is under ("" when unknown)
    public string CommentId { get; set; } = default!;
    public string FromId { get; set; } = "";
    public string Username { get; set; } = "";
    public string Text { get; set; } = "";
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    public DateTime? AnsweredAt { get; set; }
    public string? AnsweredBy { get; set; }                // automation | manual
}

// Durable work queue: webhook events (and delayed public replies) are written here BEFORE we answer BoxAPI, so a restart loses nothing.
public class QueuedEvent
{
    public long Id { get; set; }
    public string Kind { get; set; } = default!;           // IncomingEvent | EchoEvent | FollowResult | PostbackEvent | ActionResultEvent | PublicReply
    public string Payload { get; set; } = default!;        // JSON
    public Guid? AccountId { get; set; }                   // PublicReply only: used for the hourly/daily caps
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    public DateTime AvailableAt { get; set; } = DateTime.UtcNow;   // in the future = delayed (anti-spam)
    public DateTime? LastAttemptAt { get; set; }
    public DateTime? LockedUntil { get; set; }             // claimed by a worker until then
    public int Attempts { get; set; }
    public DateTime? ProcessedAt { get; set; }
    public string? Error { get; set; }
}

// A browser/phone that asked for "new direct message" notifications (Web Push).
public class PushDevice
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid UserId { get; set; }
    public string Endpoint { get; set; } = default!;
    public string P256dh { get; set; } = default!;
    public string Auth { get; set; } = default!;
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
}


// ---------- admin panel: roles, settings, errors, notifications, subscription history ----------
public enum AdminRole { SuperAdmin = 1, Support = 2 }

// Staff besides the phones listed in config "SuperAdmin:Phones" (those are always super admins).
public class AdminUser
{
    public Guid UserId { get; set; }
    public User User { get; set; } = default!;
    public AdminRole Role { get; set; } = AdminRole.Support;
    public bool IsActive { get; set; } = true;
    public Guid? CreatedBy { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
}

// Key/value system settings edited in the admin panel (no code change / redeploy).
public class SystemSetting
{
    public string Key { get; set; } = default!;
    public string? Value { get; set; }
    public DateTime UpdatedAt { get; set; } = DateTime.UtcNow;
}

// Errors worth looking at (a simple built-in log, not a monitoring system).
public enum ErrorKind { Send = 1, Instagram = 2, Payment = 3, Webhook = 4, Sms = 5, Processing = 6 }
public enum ErrorState { New = 0, Reviewed = 1 }
public class SystemError
{
    public long Id { get; set; }
    public ErrorKind Kind { get; set; }
    public string Message { get; set; } = default!;
    public Guid? UserId { get; set; }
    public Guid? AccountId { get; set; }
    public ErrorState State { get; set; } = ErrorState.New;
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
}

// In-app announcement from the admin. Audience: all | active (paid subscription) | nosub | user.
public class Notification
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public string Title { get; set; } = default!;
    public string Body { get; set; } = default!;
    public string Audience { get; set; } = "all";
    public Guid? TargetUserId { get; set; }
    public Guid? CreatedBy { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
}
public class NotificationRead
{
    public Guid NotificationId { get; set; }
    public Guid UserId { get; set; }
    public DateTime ReadAt { get; set; } = DateTime.UtcNow;
}

// Every subscription start/extension/cancel (payment or admin), for the user's history.
public class SubscriptionEvent
{
    public long Id { get; set; }
    public Guid TenantId { get; set; }
    public Guid? PlanId { get; set; }
    public string PlanName { get; set; } = "";
    public string Action { get; set; } = default!;         // purchase | admin_grant | admin_extend | admin_revoke
    public int? Days { get; set; }
    public DateTime? ExpireAfter { get; set; }
    public DateTime StartedAt { get; set; } = DateTime.UtcNow;   // "start date" of the period this event created
    public string Source { get; set; } = "";               // payment | admin
    public string? Note { get; set; }
    public Guid? AdminUserId { get; set; }                 // who did it (admin actions only)
    public string? Reason { get; set; }                    // why (admin actions only)
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
}

// Every OTP verification attempt (success or failure), for the admin's login history.
public class AuthLog
{
    public long Id { get; set; }
    public Guid? UserId { get; set; }
    public string Phone { get; set; } = "";
    public bool Success { get; set; }
    public string? Reason { get; set; }
    public string? Ip { get; set; }
    public string? UserAgent { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
}
