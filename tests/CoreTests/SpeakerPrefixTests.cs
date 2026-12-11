using MysteryGame.Core.Llm;
using Xunit;

namespace MysteryGame.Tests
{
    public class SpeakerPrefixTests
    {
        [Theory]
        [InlineData("HOST: HOST: HOST: Welcome back, detectives.", "Welcome back, detectives.")]
        [InlineData("**Host**: Roll again!", "Roll again!")]
        [InlineData("The Host - \"Tick tock.\"", "Tick tock.")]
        [InlineData("[HOST]: Ha ha!", "Ha ha!")]
        [InlineData("Welcome to the host's party.", "Welcome to the host's party.")]
        public void Host_tags_are_removed(string raw, string expected) => Assert.Equal(expected, SpeakerPrefix.Strip(raw));

        [Fact]
        public void Npc_name_tags_are_removed_but_names_inside_the_text_stay()
        {
            Assert.Equal("I was in the kitchen.", SpeakerPrefix.Strip("Ángela: Ángela: I was in the kitchen.", "angela", "Ángela"));
            Assert.Equal("Ángela was in the kitchen.", SpeakerPrefix.Strip("Ángela was in the kitchen.", "angela", "Ángela"));
        }

        [Fact]
        public void A_tag_with_nothing_after_it_becomes_empty() => Assert.Equal("", SpeakerPrefix.Strip("HOST:"));
    }
}
