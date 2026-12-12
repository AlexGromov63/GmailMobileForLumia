using GmailMobile.Helpers;
using Xunit;

namespace GmailMobile.Tests
{
    public class SimpleJsonTests
    {
        [Fact]
        public void ParseStringArray_Simple()
        {
            var r = SimpleJson.ParseStringArray("[\"a|b|c|d\",\"e|f|g|h\"]");
            Assert.Equal(2, r.Length);
            Assert.Equal("a|b|c|d", r[0]);
            Assert.Equal("e|f|g|h", r[1]);
        }

        [Fact]
        public void ParseStringArray_Escapes()
        {
            var r = SimpleJson.ParseStringArray("[\"id|sub\\\"j|from|line\\nbreak\"]");
            Assert.Single(r);
            Assert.Equal("id|sub\"j|from|line\nbreak", r[0]);
        }

        [Fact]
        public void ParseStringArray_UnicodeEscape()
        {
            var r = SimpleJson.ParseStringArray("[\"\\u0041\\u0042|\\u00e9\"]");
            Assert.Single(r);
            Assert.Equal("AB|é", r[0]);
        }

        [Fact]
        public void ParseStringArray_ToleratesJunk()
        {
            var r = SimpleJson.ParseStringArray("[ 123, \"ok|x\", null ]");
            Assert.Single(r);
            Assert.Equal("ok|x", r[0]);
        }

        [Fact]
        public void GetString_ExtractsToken()
        {
            var json = "{\"access_token\":\"abc123\",\"expires_in\":3600,\"token_type\":\"Bearer\"}";
            Assert.Equal("abc123", SimpleJson.GetString(json, "access_token"));
            Assert.Equal("3600", SimpleJson.GetString(json, "expires_in"));
            Assert.Null(SimpleJson.GetString(json, "refresh_token"));
        }

        [Fact]
        public void ParseStringArray_Empty()
        {
            Assert.Empty(SimpleJson.ParseStringArray("[]"));
            Assert.Empty(SimpleJson.ParseStringArray(""));
            Assert.Empty(SimpleJson.ParseStringArray(null));
        }
    }
}
