using System.Text.Json;
using InstaSaaS.Domain;
using InstaSaaS.Engine;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Xunit;

namespace InstaSaaS.Tests;

public class DurableQueueTests
{
    [Fact]
    public void Queue_payloads_survive_a_json_roundtrip()
    {
        var box = Guid.NewGuid();
        var ev = new IncomingEvent("e1", box, TriggerType.Comment, "u1", "buyer", "قیمت؟", "m1", "c1", IsStoryReply: false, StoryUrl: null);
        var back = Assert.IsType<IncomingEvent>(EventQueue.Deserialize(nameof(IncomingEvent), JsonSerializer.Serialize(ev, EventQueue.Json)));
        Assert.Equal(ev, back);

        var job = new PublicReplyJob(Guid.NewGuid(), "c9", "thanks");
        Assert.Equal(job, Assert.IsType<PublicReplyJob>(EventQueue.Deserialize("PublicReply", JsonSerializer.Serialize(job, EventQueue.Json))));
        Assert.Null(EventQueue.Deserialize("Nope", "{}"));
    }

    [Fact]
    public async Task Public_reply_is_queued_with_a_delay_instead_of_sent_inline_when_antispam_is_on()
    {
        using var db = new TestDb();
        var w = Seed.TenantWithPage(db);
        var a = Seed.AddAutomation(db, w, "info", trigger: TriggerType.Comment);
        using (var c = db.New())
        {
            var x = await c.Automations.FirstAsync(q => q.Id == a.Id);
            x.ReplyChannel = ReplyChannel.Comment; x.PublicReplyText = "thanks!"; await c.SaveChangesAsync();
        }
        var ig = new FakeIg();
        using var ctx = db.New();
        var gate = new FollowGateService(ctx, ig, NullLogger<FollowGateService>.Instance);
        var proc = new AutomationProcessor(ctx, ig, gate, NullLogger<AutomationProcessor>.Instance,
            Options.Create(new AntispamOptions { MinDelaySeconds = 10, MaxDelaySeconds = 10 }));

        await proc.ProcessAsync(Seed.Comment(w, "info"), default);

        Assert.DoesNotContain(ig.Calls, c => c.Kind == "reply_comment");           // nothing sent yet
        var q = await ctx.QueuedEvents.SingleAsync();
        Assert.Equal("PublicReply", q.Kind);
        Assert.True(q.AvailableAt > DateTime.UtcNow.AddSeconds(5));                  // delayed
        Assert.Equal("thanks!", ((PublicReplyJob)EventQueue.Deserialize(q.Kind, q.Payload)!).Text);
    }

    [Fact]
    public void Public_texts_include_the_variants_and_ignore_bad_data()
    {
        var a = new Automation { PublicReplyText = "one", PublicReplyVariants = "[\"two\",\" \",\"one\",\"three\"]" };
        Assert.Equal(new[] { "one", "two", "three" }, AutomationScope.PublicTexts(a));
        Assert.Contains(AutomationScope.PickPublicText(a), new[] { "one", "two", "three" });
        Assert.Equal(new[] { "one" }, AutomationScope.PublicTexts(new Automation { PublicReplyText = "one", PublicReplyVariants = "not json" }));
        Assert.Null(AutomationScope.PickPublicText(new Automation()));
    }
}
