using Pine.WebApi;
using Xunit;
namespace Pine.Tests;

[Trait("Category", "Unit")]
public class RulesTests
{
    [Theory]
    [InlineData("draft", false, false)]
    [InlineData("pending", false, false)]
    [InlineData("published", false, true)]
    [InlineData("reserved", false, true)]
    [InlineData("sold", false, false)]
    [InlineData("draft", true, true)]
    public void VisibilityHonorsOwnership(string status, bool owner, bool expected)
    {
        var seller = Guid.NewGuid(); var l = new Listing { SellerId = seller, Status = status };
        Assert.Equal(expected, ListingRules.CanRead(l, owner ? seller : null));
        Assert.True(ListingRules.CanEdit(l, seller)); Assert.False(ListingRules.CanEdit(l, Guid.NewGuid()));
    }
    [Fact]
    public void EditingResetsModerationAndNormalizesText()
    {
        var l = new Listing { Status = "published" };
        var r = new ListingRequest("  Example phone  ", "  A sufficiently detailed description of a phone  ", 10.25m, Guid.NewGuid(), "new", " Dubai ");
        ListingRules.Apply(l, r);
        Assert.Equal("draft", l.Status); Assert.Equal("Example phone", l.Title);
        Assert.Equal(r.Description.Trim(), l.Description); Assert.Equal(r.Price, l.Price);
        Assert.Equal(r.CategoryId, l.CategoryId); Assert.Equal("new", l.Condition); Assert.Equal("Dubai", l.Location);
    }
    [Theory]
    [InlineData("png", "image/png")]
    [InlineData("jpeg", "image/jpeg")]
    [InlineData("webp", "image/webp")]
    [InlineData("exe", null)]
    public void MediaRejectsUnknownMagic(string kind, string? expected)
    {
        var bytes = kind switch { "png" => new byte[] { 137, 80, 78, 71, 13, 10, 26, 10, 0, 0, 0, 0 }, "jpeg" => new byte[] { 255, 216, 255, 0, 0, 0, 0, 0, 0, 0, 0, 0 }, "webp" => System.Text.Encoding.ASCII.GetBytes("RIFF0000WEBP"), _ => new byte[12] };
        Assert.Equal(expected, MediaController.ImageType(bytes)); Assert.Null(MediaController.ImageType([]));
    }
}
