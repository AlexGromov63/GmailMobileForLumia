using GmailMobile.Helpers;
using GmailMobile.Models;
using Xunit;

namespace GmailMobile.Tests
{
    public class EmailParserTests
    {
        [Fact]
        public void Parse_ValidRaw_ReturnsAllFields()
        {
            var email = EmailParser.Parse("abc123|Hello|alice@example.com|Body text");

            Assert.Equal("abc123", email.Id);
            Assert.Equal("Hello", email.Subject);
            Assert.Equal("alice@example.com", email.From);
            Assert.Equal("Body text", email.Body);
        }

        [Fact]
        public void Parse_LegacyTwoPart_ReturnsDefaults()
        {
            var email = EmailParser.Parse("abc123|Hello world");

            Assert.Equal("abc123", email.Id);
            Assert.Equal("Hello world", email.Body);
            Assert.Equal("(no subject)", email.Subject);
            Assert.Equal("unknown", email.From);
        }

        [Fact]
        public void Parse_MissingBody_ReturnsEmptyBody()
        {
            var email = EmailParser.Parse("only-id");
            Assert.Equal("only-id", email.Id);
            Assert.Equal("", email.Body);
        }

        [Fact]
        public void Parse_EmptyId_GeneratesGuid()
        {
            var email = EmailParser.Parse("|body");
            Assert.False(string.IsNullOrEmpty(email.Id));
            Assert.Equal("body", email.Body);
        }

        [Fact]
        public void ParseAll_Null_ReturnsEmptyArray()
        {
            var result = EmailParser.ParseAll(null!);
            Assert.Empty(result);
        }

        [Fact]
        public void ParseAll_MultipleItems_ParsesEach()
        {
            var result = EmailParser.ParseAll(new[] { "1|one", "2|two" });
            Assert.Equal(2, result.Length);
            Assert.Equal("1", result[0].Id);
            Assert.Equal("one", result[0].Body);
            Assert.Equal("2", result[1].Id);
            Assert.Equal("two", result[1].Body);
        }
    }
}
