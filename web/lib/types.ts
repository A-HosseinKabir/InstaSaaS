export type TriggerType = 'Comment' | 'Dm';
export type MatchType = 'Exact' | 'Contains';
export type MessageType = 'Text' | 'Image' | 'Button' | 'Audio' | 'Video' | 'Showcase';
export type DmScope = 'AllMessages' | 'StoryReplyOnly';
export type CommentScope = 'AllPosts' | 'SpecificPosts' | 'Live';
// ReplyChannel is a [Flags] enum; the API serializes combined values as "Comment, Dm"
export type ReplyChannel = 'Comment' | 'Dm' | 'Comment, Dm';
export type Role = 'Owner' | 'Admin' | 'Viewer' | 'Delegate';

export interface ResponseDto { messageType: MessageType; content: string; requireFollow: boolean }

export interface AutomationDto {
  accountId: string;
  triggerType: TriggerType;
  keywords: string;
  matchType: MatchType;
  priority: number;
  followUpAfterHours: number | null;
  followUpText: string | null;
  isActive: boolean;
  responses: ResponseDto[];
  dmScope: DmScope;
  commentScope: CommentScope;
  postIds: string[];
  matchAll: boolean;
  replyChannel: ReplyChannel;
  publicReplyText: string | null;
  publicReplyVariants?: string[];
  requireFollow: boolean;
  followNoticeText: string | null;
  followButtonText: string | null;
}
export interface Automation extends AutomationDto { id: string }

export interface ConflictSettings {
  dmScope: DmScope; commentScope: CommentScope; postCount: number; replyChannel: ReplyChannel;
  publicReplyText: string | null; requireFollow: boolean; followNoticeText: string | null; followButtonText: string | null;
}
export interface KeywordConflict { automationId: string; keyword: string; allKeywords: string; matchAll: boolean; responses: ResponseDto[]; settings: ConflictSettings }
export interface PostView { id: string; mediaType: string | null; imageUrl: string | null; permalink: string | null; caption: string | null; timestamp: string | null }
export interface ReportData { days: number; dmReplies: number; commentReplies: number; followersGained: number }
export interface TicketRow { id: string; subject: string; status: 'Open' | 'Answered' | 'Closed' | 'InReview'; createdAt: string; updatedAt: string }
export interface TicketMsg { id: string; fromStaff: boolean; body: string; createdAt: string }
export interface TicketDetail { id: string; subject: string; status: TicketRow['status']; createdAt: string; messages: TicketMsg[] }

export interface Account { id: string; username: string; isActive: boolean; expiresAt: string | null; profilePhotoUrl: string | null; ghostMode: boolean; perms: number }
export interface Plan {
  id: string; name: string; description: string | null; durationDays: number;
  maxInstagramAccounts: number; maxAutomations: number; maxRepliesPerMonth: number | null;
  features: string[]; priceRial: number; priceToman: number; finalRial: number; finalToman: number;
  discountPercent: number; discountEndsAt: string | null;
}
export interface PlansResponse { plans: Plan[]; features: { key: string; title: string }[] }
export interface Subscription {
  status: 'Trial' | 'Active' | 'Expired' | 'Cancelled';
  plan: string | null; expireDate: string | null; daysLeft: number | null;
  limits: { planName: string; maxAccounts: number; maxActiveAutomations: number; maxRepliesPerMonth: number | null; features: string[] };
  usage: { accounts: number; activeAutomations: number; repliesThisMonth: number };
}
export interface Quote { original: number; planDiscount: number; couponDiscount: number; final: number; finalToman: number; couponError: string | null }
export interface Invoice { id: string; amountRial: number; originalAmountRial: number; discountRial: number; status: 'Pending' | 'Paid' | 'Failed'; createdAt: string; planId: string }

// ---- admin panel ----
export interface AdminStats {
  users: number; newUsersToday: number; newUsers7d: number; blockedUsers: number; tenantsPaidActive: number; tenantsTrial: number; tenantsExpired: number;
  pages: number; activeAutomations: number; messagesToday: number; repliesThisMonth: number;
  revenueTodayToman: number; revenueMonthToman: number; revenueTotalToman: number; revenue30dToman: number; pendingInvoices: number;
  revenueByDay: { day: string; toman: number }[]; signupsByDay: { day: string; count: number }[];
  alerts: { disconnectedPages: number; failedSendsToday: number; failedPayments30d: number; openTickets: number; newErrors: number };
}
export interface AdminUserRow { id: string; name: string | null; phone: string; createdAt: string; lastActiveAt: string | null; isBlocked: boolean; tenantId: string | null; plan: string | null; status: string | null; expireDate: string | null; pages: number }
export interface Paged<T> { total: number; page: number; pageSize: number; items: T[] }
export interface AdminHistory { id: number; planName: string; action: string; days: number | null; expireAfter: string | null; startedAt: string; source: string; note: string | null; createdAt: string }
export interface AdminTenant {
  tenantId: string; name: string | null; role: string; isOwner: boolean; plan: string | null; planId: string | null; status: string; expireDate: string | null; startedAt: string | null;
  limits: { planName: string; maxAccounts: number; maxActiveAutomations: number; maxRepliesPerMonth: number | null; maxTeamMembers: number };
  usage: { accounts: number; activeAutomations: number; repliesThisMonth: number; teamMembers: number };
  accounts: { id: string; username: string; instagramUserId: string; isActive: boolean; status: string; createdAt: string }[];
  history: AdminHistory[];
}
export interface AdminUserDetail { id: string; name: string | null; phone: string; createdAt: string; lastActiveAt: string | null; isBlocked: boolean; blockReason: string | null; logins: { id: number; success: boolean; reason: string | null; ip: string | null; userAgent: string | null; createdAt: string }[]; tenants: AdminTenant[]; invoices: { id: string; amountToman: number; status: string; createdAt: string; track: string | null }[] | null }
export interface AdminPayment { id: string; phone: string | null; name: string | null; plan: string | null; amountToman: number; originalToman: number; discountToman: number; coupon: string | null; status: string; createdAt: string; track: string | null; refId: string | null }
export interface AdminPlan {
  id: string; name: string; description: string | null; priceToman: number; durationDays: number; maxInstagramAccounts: number; maxAutomations: number;
  maxRepliesPerMonth: number | null; maxTeamMembers: number; features: string[]; discountPercent: number; discountEndsAt: string | null;
  isActive: boolean; isPublic: boolean; isTrialPlan: boolean; sortOrder: number; finalToman: number; tenants: number; invoices: number;
}
export interface AdminCoupon { id: string; code: string; percent: number; amountToman: number; maxUses: number | null; usedCount: number; expiresAt: string | null; planId: string | null; isActive: boolean; createdAt: string; maxUsesPerTenant: number | null; minAmountToman: number }
export interface AdminAuditRow { id: number; admin: string | null; action: string; target: string; detail: string | null; oldValue: string | null; newValue: string | null; createdAt: string }
export interface LogItem { id: number; accountId: string; eventType: string; status: string; errorMessage: string | null; createdAt: string }
export interface Member { userId: string; phone: string; role: Role; isOwner: boolean; createdAt: string }
export interface PendingInvite { id: string; phone: string; role: Role; expiresAt: string }
export interface MyInvite { id: string; tenant: string; role: Role; expiresAt: string }
export interface TenantRow { tenantId: string; name: string; role: Role; isOwner: boolean; current: boolean }

export interface MessageButton { type: 'web_url' | 'postback'; title: string; url?: string; payload?: string }
export interface ButtonContent { message: string; buttons: MessageButton[] }

export interface ShowcaseButton { type: 'web_url'; title: string; url: string }
export interface ShowcaseCard { title: string; subtitle: string; imageUrl: string; buttons: ShowcaseButton[] }
export interface ShowcaseContent { elements: ShowcaseCard[] }

export type InboxLabelKey = 'AwaitingPayment' | 'Purchased' | 'NeedsFollowUp' | 'Important';
export interface InboxConversation {
  id: string; igUserId: string; username: string; profilePhotoUrl: string | null;
  lastPreview: string; lastAt: string; lastDirection: 'In' | 'Out'; unread: number; labels: InboxLabelKey[]; canReply: boolean;
  starred: boolean; pinned: boolean;
}
export interface InboxMessage {
  id: string; direction: 'In' | 'Out'; kind: 'text' | 'image' | 'video' | 'audio' | 'other';
  text: string | null; mediaUrl: string | null; storyUrl: string | null; source: string; createdAt: string;
}
export interface InboxThread {
  conversation: InboxConversation & { lastInboundAt: string | null; ghostMode: boolean };
  hasMore: boolean; messages: InboxMessage[];
}

export interface PageAccessRow { id: string; name: string; phone: string; perms: string[]; joined: boolean; createdAt: string }
export interface CommentPost {
  id: string; mediaType: string | null; imageUrl: string | null; permalink: string | null; caption: string | null; timestamp: string | null;
  unanswered: number; total: number;
}
export interface CommentPostsData { updatedAt: string | null; posts: CommentPost[]; others: { mediaId: string; unanswered: number; total: number }[] }
export interface CommentRow { id: string; username: string; fromId: string; text: string; createdAt: string; answered: boolean; answeredBy: string | null }
