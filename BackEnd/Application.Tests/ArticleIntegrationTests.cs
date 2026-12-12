using Application.Capabilities.Content;
using OnlineShop.Domain.Entities;
using Xunit;
using static Application.Capabilities.Content.ArticleValidation;

namespace Application.Tests;

public sealed class ArticleIntegrationTests
{
    internal static ArticleDraftInput Draft(string suffix) => new(Protocol, "draft", "studio-" + suffix,
        "content-" + suffix, 1, "intent-" + suffix, new string('a', 64),
        new ArticleTranslations(new ArticleLocalized("عنوان آزمایشی", new string('i', 90),
            "<h2>FAQ</h2><p>" + new string('b', 600) + "</p><p><a href=\"/products/example\">link</a></p>",
            new string('c', 70), "excerpt", new string('d', 90), "a,b,c"), null));

    [Theory]
    [InlineData("<script>alert(1)</script>")]
    [InlineData("<p onclick=\"alert(1)\">x</p>")]
    [InlineData("<a href=\"javascript:alert(1)\">x</a>")]
    [InlineData("<a href=\"//outside.example/blog/x\">x</a>")]
    [InlineData("<a href=\"/blog/../x\">x</a>")]
    [InlineData("<svg><script>alert(1)</script></svg>")]
    [InlineData("<![CDATA[<script>]]>")]
    [InlineData("<!DOCTYPE x [<!ENTITY x SYSTEM 'file:///etc/passwd'>]>&x;")]
    [InlineData("<p>unfinished")]
    [InlineData("<p xmlns=\"urn:test\">x</p>")]
    public void Rejects_unsafe_or_unparseable_html(string html) =>
        Assert.Throws<ArgumentException>(() => StrictHtml(html, 1000));

    [Fact]
    public void Allows_local_links_and_escapes_text()
    {
        Assert.Equal("<h2>FAQ</h2><p><a href=\"/fa/blog/test\">A &amp; B</a></p>",
            StrictHtml("<h2>FAQ</h2><p><a href=\"/fa/blog/test\">A &amp; B</a></p>", 1000));
        Assert.Equal("&lt;script&gt;", StrictHtml("&lt;script&gt;", 1000));
        Assert.Equal("", StrictHtml(null, 1000));
    }

    [Fact]
    public void Draft_is_inactive_and_cannot_request_publication()
    {
        var input = Draft("unit");
        var blog = ToBlog(NormalizeDraft(input), 42);
        Assert.False(blog.IsActive);
        Assert.Equal(42, blog.AuthorId);
        Assert.Equal(0, blog.CreatedBy);
        Assert.Throws<ArgumentException>(() => NormalizeDraft(input with { Status = "published" }));
        Assert.Throws<ArgumentException>(() => NormalizeDraft(input with { Slug = "x/../y" }));
        Assert.Throws<ArgumentException>(() => NormalizeDraft(input with { ContentHash = "invalid" }));
        var original = Snapshot(blog);
        blog.Update(42, titleFa: "edited");
        Assert.NotEqual(original, Snapshot(blog));
    }

    [Fact]
    public void Lifecycle_signature_message_has_distinct_domain_and_explicit_null_predecessor()
    {
        var link = ArticleIntegrationLink.Create("client", "content", 2, "intent",
            new string('a',64), new string('b',64), new string('c',64), "revision-key", 42, DateTime.UtcNow, 123);
        var approval = new SignedArticleApproval("key", "approval", "human", 1, "123", 100, 190, null);
        const string audience = "https://api.example.test/mcp/service";
        const string destination = "https://example.test/fa/blog/original";
        var expected = string.Join("\n", new[] {
            "content-lifecycle-approval-v1", "content-approval-v2", audience, "client", "42", "content", "2",
            "intent", new string('a',64), new string('b',64), "revision-key", "replace-key",
            "123", "approval", "human", "1", "100", "190", "key", destination, "none", "none", "none", "none"
        });
        Assert.Equal(expected, System.Text.Encoding.UTF8.GetString(
            ArticleApprovalAuthority.LifecycleMessage(audience, link, "replace-key", approval, destination, null)));
    }

    [Fact]
    public void Approval_expires_and_is_one_use()
    {
        var now = DateTime.UtcNow;
        var link = ArticleIntegrationLink.Create("client", "content", 1, "intent",
            new string('a', 64), new string('b', 64), new string('c', 64), "draft-1", 42, now);
        Assert.False(link.CanPublish(now));
        link.Approve(7, now, now);
        Assert.True(link.CanPublish(now.AddMinutes(29)));
        Assert.False(link.CanPublish(now.AddMinutes(30)));
        link.Publish("publish-1", now.AddMinutes(1));
        Assert.False(link.CanPublish(now.AddMinutes(2)));
        Assert.Throws<InvalidOperationException>(() => link.Approve(7, now.AddMinutes(2), now));
    }
}
