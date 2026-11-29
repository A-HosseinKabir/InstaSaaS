using InstaSaaS.Domain;
using InstaSaaS.Engine;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace InstaSaaS.Tests;

public class CommentTests
{
    [Fact]
    public async Task Comment_is_recorded_once_and_starts_unanswered()
    {
        using var t = new TestDb();
        var w = Seed.TenantWithPage(t);
        using var db = t.New();
        var svc = new CommentService(db);
        var ev = Seed.Comment(w, "قیمت؟", "u9", "cm-1");
        await svc.RecordAsync(ev, default);
        await svc.RecordAsync(ev, default);                    // webhook retry

        var c = await db.Comments.SingleAsync();
        Assert.Equal("media1", c.MediaId);
        Assert.Null(c.AnsweredAt);
    }

    [Fact]
    public async Task Marking_answered_is_idempotent_and_keeps_the_first_source()
    {
        using var t = new TestDb();
        var w = Seed.TenantWithPage(t);
        using var db = t.New();
        var svc = new CommentService(db);
        await svc.RecordAsync(Seed.Comment(w, "hi", "u9", "cm-1"), default);
        var accId = (await db.InstagramAccounts.SingleAsync()).Id;

        await svc.MarkAnsweredAsync(accId, "cm-1", "automation", default);
        await svc.MarkAnsweredAsync(accId, "cm-1", "manual", default);
        var c = await db.Comments.SingleAsync();
        Assert.NotNull(c.AnsweredAt);
        Assert.Equal("automation", c.AnsweredBy);
    }

    [Fact]
    public async Task Our_own_replies_are_not_recorded_as_comments()
    {
        using var t = new TestDb();
        var w = Seed.TenantWithPage(t);
        using var db = t.New();
        var own = (await db.InstagramAccounts.SingleAsync()).InstagramUserId;
        await new CommentService(db).RecordAsync(Seed.Comment(w, "thanks!", own, "cm-2"), default);
        Assert.Equal(0, await db.Comments.CountAsync());
    }
}
