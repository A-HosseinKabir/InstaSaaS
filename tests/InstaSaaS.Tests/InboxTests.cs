using InstaSaaS.Api;
using InstaSaaS.Domain;
using InstaSaaS.Engine;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace InstaSaaS.Tests;

public class InboxTests
{
    private static InboxService Svc(AppDbContext db) => new(db);

    [Fact]
    public async Task Inbound_message_creates_conversation_with_unread_and_unanswered_state()
    {
        using var t = new TestDb();
        var w = Seed.TenantWithPage(t);
        using var db = t.New();
        await Svc(db).RecordInboundAsync(Seed.Dm(w, "سلام", "cust1"), default);

        var c = await db.Conversations.SingleAsync();
        Assert.Equal("cust1", c.IgUserId);
        Assert.Equal(1, c.UnreadCount);
        Assert.Equal(MessageDirection.In, c.LastDirection);
        Assert.NotNull(c.LastInboundAt);
        Assert.Equal("سلام", c.LastPreview);
    }

    [Fact]
    public async Task Same_webhook_twice_is_stored_once()
    {
        using var t = new TestDb();
        var w = Seed.TenantWithPage(t);
        using var db = t.New();
        var ev = Seed.Dm(w, "hi", "cust1", id: "evt-1");
        await Svc(db).RecordInboundAsync(ev, default);
        await Svc(db).RecordInboundAsync(ev, default);
        Assert.Equal(1, await db.InboxMessages.CountAsync());
        Assert.Equal(1, (await db.Conversations.SingleAsync()).UnreadCount);
    }

    [Fact]
    public async Task Outbound_message_marks_conversation_answered_and_keeps_unread()
    {
        using var t = new TestDb();
        var w = Seed.TenantWithPage(t);
        using var db = t.New();
        var svc = Svc(db);
        await svc.RecordInboundAsync(Seed.Dm(w, "price?", "cust1"), default);
        var acc = await db.InstagramAccounts.SingleAsync();
        await svc.RecordOutboundAsync(acc, "cust1", "buyer", "text", "100", null, "manual", default);

        var c = await db.Conversations.SingleAsync();
        Assert.Equal(MessageDirection.Out, c.LastDirection);
        Assert.Equal(1, c.UnreadCount);                      // unread is our own state; only the dashboard's "read" call clears it
        Assert.Equal(2, await db.InboxMessages.CountAsync());
    }

    [Fact]
    public async Task Echo_of_a_message_we_just_sent_is_not_duplicated_but_an_instagram_app_reply_is_stored()
    {
        using var t = new TestDb();
        var w = Seed.TenantWithPage(t);
        using var db = t.New();
        var svc = Svc(db);
        await svc.RecordInboundAsync(Seed.Dm(w, "hello", "cust1"), default);
        var acc = await db.InstagramAccounts.SingleAsync();
        await svc.RecordOutboundAsync(acc, "cust1", "buyer", "text", "answer", null, "manual", default);

        await svc.RecordEchoAsync(new EchoEvent("e1", w.BoxAccountId, "cust1", "answer", null, null, "m1"), default);       // echo of our send
        Assert.Equal(2, await db.InboxMessages.CountAsync());
        await svc.RecordEchoAsync(new EchoEvent("e2", w.BoxAccountId, "cust1", "typed in the app", null, null, "m2"), default);
        Assert.Equal(3, await db.InboxMessages.CountAsync());
    }

    [Fact]
    public async Task Media_only_message_is_stored_but_not_matched_by_automations()
    {
        using var t = new TestDb();
        var w = Seed.TenantWithPage(t);
        Seed.AddAutomation(t, w, "hi", trigger: TriggerType.Dm);
        using var db = t.New();
        var ev = Seed.Dm(w, "", "cust1") with { AttachmentType = "image", AttachmentUrl = "https://cdn/x.jpg", MessageId = "m9" };
        await Svc(db).RecordInboundAsync(ev, default);
        var m = await db.InboxMessages.SingleAsync();
        Assert.Equal("image", m.Kind);
        Assert.Equal("🖼 تصویر", (await db.Conversations.SingleAsync()).LastPreview);

        var ig = new FakeIg();
        var (proc, _) = Make.Engine(t, ig, out _);
        await proc.ProcessAsync(ev, default);
        Assert.Empty(ig.Calls);
    }

    [Fact]
    public async Task Commenter_username_is_added_to_an_existing_conversation()
    {
        using var t = new TestDb();
        var w = Seed.TenantWithPage(t);
        using var db = t.New();
        var svc = Svc(db);
        await svc.RecordInboundAsync(Seed.Dm(w, "hi", "cust1") with { SenderUsername = "" }, default);
        await svc.NoteUsernameAsync(w.BoxAccountId, "cust1", "sara", default);
        Assert.Equal("sara", (await db.Conversations.SingleAsync()).Username);
        await svc.NoteUsernameAsync(w.BoxAccountId, "unknown", "x", default);        // no conversation: nothing is created
        Assert.Equal(1, await db.Conversations.CountAsync());
    }

    [Fact]
    public void Real_envelope_with_attachment_and_echo_is_parsed()
    {
        var acc = Guid.NewGuid();
        string Env(string msg) => $$"""{"event_type":"messaging","account_id":"{{acc}}","data":{"sender":{"id":"S"},"recipient":{"id":"R"},"message":{{msg}}}}""";
        var photo = BoxApiWebhookParser.Parse(Env("""{"mid":"m1","attachments":[{"type":"image","payload":{"url":"https://cdn/a.jpg"}}]}"""), "", out _);
        var ev = Assert.IsType<IncomingEvent>(photo);
        Assert.Equal("image", ev.AttachmentType); Assert.Equal("m1", ev.MessageId); Assert.Equal("", ev.Text);

        var echo = BoxApiWebhookParser.Parse(Env("""{"mid":"m2","text":"hi","is_echo":true}"""), "", out _);
        var e = Assert.IsType<EchoEvent>(echo);
        Assert.Equal("R", e.CustomerId);
    }

    [Fact]
    public async Task Story_reply_is_detected_and_its_preview_is_stored()
    {
        using var t = new TestDb();
        var w = Seed.TenantWithPage(t);
        using var db = t.New();
        var ev = Seed.Dm(w, "Test", "cust1") with { IsStoryReply = true, StoryUrl = "https://cdn/story.jpg" };
        await Svc(db).RecordInboundAsync(ev, default);
        Assert.Equal("https://cdn/story.jpg", (await db.InboxMessages.SingleAsync()).StoryUrl);
    }

    [Fact]
    public void Real_story_reply_payload_is_flagged_with_its_preview()
    {
        var acc = Guid.NewGuid();
        var json = $$"""{"event_type":"messaging","account_id":"{{acc}}","data":{"sender":{"id":"S"},"recipient":{"id":"R"},"message":{"mid":"m9","text":"Test","reply_to":{"story":{"url":"https://cdn/s.jpg","id":"1804"}}}}}""";
        var ev = Assert.IsType<IncomingEvent>(BoxApiWebhookParser.Parse(json, "", out _));
        Assert.True(ev.IsStoryReply);
        Assert.Equal("https://cdn/s.jpg", ev.StoryUrl);
        Assert.Equal("Test", ev.Text);
    }
}
