// The cloud transcriber was renamed in the code (the "groq" switch became the cloud switch, ChatCallbacks.Groq
// became CloudTranscribe), but the preference file keeps its keys. These tests pin what a user's file means on launch and
// after a save: the old flag "groq": true, cloudVoice and cloudVoiceChoice are never lost.
using System.Text.Json.Nodes;
using Piloto.Connection;
using Xunit;
namespace Piloto.Tests;
/// <summary>
/// The cloud transcriber was renamed in the code, but the preferences file keeps the groq, cloudVoice and
/// cloudVoiceChoice keys.
/// </summary>
public sealed class PreferenceMigrationTests
{
    // A ChatGPT connection with the local Whisper: the route where the cloud transcriber is eligible.
    static JsonObject Saved(string extra) =>
        JsonNode.Parse("{\"provider\":\"chatgpt\",\"localVoice\":true,\"language\":\"auto\"" + (extra.Length > 0 ? "," + extra : "")
            + "}")!.AsObject();

    /// <summary>On launch, each combination of groq and cloudVoice in the file resolves to the expected transcriber.</summary>
    [Theory]
    [InlineData("\"groq\":true", "groq")]
    [InlineData("\"groq\":false", "")]
    [InlineData("\"cloudVoice\":\"groq\"", "groq")]
    [InlineData("\"cloudVoice\":\"gemini\"", "gemini")]
    [InlineData("\"cloudVoice\":\"gemini\",\"groq\":true", "gemini")]
    [InlineData("\"cloudVoice\":\"\",\"groq\":true", "")]
    [InlineData("\"cloudVoice\":\"whisper\"", "")]
    public void LaunchReadsTheTranscriberOfAnyFile(string fields, string expected) =>
        Assert.Equal(expected, ConnectionService.CloudVoiceChoice(Saved(fields)));

    /// <summary>An old file with "groq": true stays on Groq after saving, now without the old key.</summary>
    [Fact]
    public void AFileFromBefore005BKeepsGroqAfterASave()
    {
        var old = Saved("\"groq\":true");
        var next = Saved("\"groq\":true");
        ConnectionService.WriteCloudVoice(next, old);
        Assert.Equal("groq", (string?)next["cloudVoice"]);
        Assert.False(next.ContainsKey("groq"));
        Assert.False(next.ContainsKey("cloudVoiceChoice"));
    }

    /// <summary>The chosen transcriber and the remembered one survive a save.</summary>
    [Theory]
    [InlineData("groq")]
    [InlineData("gemini")]
    public void TheChosenTranscriberAndTheRememberedOneSurviveASave(string provider)
    {
        var prefs = Saved($"\"cloudVoice\":\"{provider}\",\"cloudVoiceChoice\":\"{provider}\"");
        var next = Saved("");
        ConnectionService.WriteCloudVoice(next, prefs);
        Assert.Equal(provider, (string?)next["cloudVoice"]);
        Assert.Equal(provider, (string?)next["cloudVoiceChoice"]);
    }

    /// <summary>On Gemini Live cloudVoice stays off, but cloudVoiceChoice keeps Gemini for the way back.</summary>
    [Fact]
    public void GeminiLiveRemembersTheChoiceWithoutUsingIt()
    {
        // Gemini Live has its own audio: cloudVoice is off there, cloudVoiceChoice keeps Gemini for the way back.
        var prefs = JsonNode.Parse("""{"provider":"gemini","cloudVoice":"gemini","cloudVoiceChoice":"gemini"}""")!.AsObject();
        var next = JsonNode.Parse("""{"provider":"gemini","groq":true}""")!.AsObject();
        ConnectionService.WriteCloudVoice(next, prefs);
        Assert.Equal("", (string?)next["cloudVoice"]);
        Assert.Equal("gemini", (string?)next["cloudVoiceChoice"]);
        Assert.False(next.ContainsKey("groq"));
    }
}
