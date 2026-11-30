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
public enum TicketStatus { Open = 0, Answered = 1, Closed = 2 }

public class User
{
    public Guid Id { get; set; } = Guid.NewGuid();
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
    public int MaxAutomations { get; set; }
    public bool IsActive { get; set; } = true;
}

public class Invoice
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid TenantId { get; set; }
    public Guid PlanId { get; set; }
    public long AmountRial { get; set; }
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
