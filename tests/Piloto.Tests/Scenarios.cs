namespace Piloto.Tests;
/// <summary>
/// Piloto's behavior scenarios. Every file of this project outside Xunit/ adds a part; Register() lists the
/// blocks in order, ScenarioTests runs each one as an xUnit test and Check counts the checks.
/// </summary>
internal static partial class Scenarios
{
    static int assertions;
    static void Check(bool ok, string name)
    {
        if (!ok) throw new InvalidOperationException(name);
        assertions++;
    }

    /// <summary>A block of scenarios: position in Register(), name and body. Each block is an xUnit test (ScenarioTests).</summary>
    internal sealed record Block(int Index, string Name, Func<Task> Body);
    /// <summary>The result of a block: name, counted checks and the error (null when it passed).</summary>
    internal sealed record Ran(string Name, int Checks, string? Error);
    static readonly List<Block> blocks = [];
    static Task Case(string name, Func<Task> body)
    {
        blocks.Add(new(blocks.Count, name, body));
        return Task.CompletedTask;
    }
    static Task Case(string name, Action body) => Case(name, () => { body(); return Task.CompletedTask; });

    /// <summary>The blocks in the order of Register(), registered only once (on the first read).</summary>
    internal static IReadOnlyList<Block> Blocks
    {
        get
        {
            lock (blocks) { if (blocks.Count == 0) Register().GetAwaiter().GetResult(); }
            return blocks;
        }
    }

    /// <summary>Runs a block and counts its checks; no error and no check becomes "block without checks".</summary>
    internal static async Task<Ran> Run(Block block)
    {
        int before = assertions;
        string? error = null;
        try { await block.Body(); }
        catch (Exception e) { error = e.GetType().Name + ": " + e.Message; Console.Error.WriteLine($"FAIL {block.Name}: {e}"); }
        int checks = assertions - before;
        if (error == null && checks == 0) error = "block without checks";
        return new(block.Name, checks, error);
    }

    static async Task Register()
    {
        await Case("bar-bounds compact", BarCompact);
        await Case("bar-bounds edge", BarEdge);
        await Case("bar-bounds other screen", BarOtherScreen);
        await Case("bar-bounds small", BarSmall);
        await Case("input-guard typing", GamepadTyping);
        await Case("input-guard defaults", PointerModeDefaults);
        await Case("input-guard drift", DriftRelative);
        await Case("input-guard stick", StickDrift);
        await Case("input-guard slow drift", ControllerSlowDrift);
        await Case("input-guard jumps", ControllerJumps);
        await Case("input-guard realign", RealignPhysical);
        await Case("input-guard retry", TransientDrift);
        await Case("input-guard", Input);
        await Case("gemini live voice", GeminiVoicePlays);
        await Case("local commands in model clients", LocalCommandClients);
        await Case("json last wins", JsonLastWins);
        await Case("realtime strict ids", LiveStrictIds);
        await Case("logical scales", LogicalScales);
        await Case("bom local", BomLocal);
        await Case("js text", JsText);
        await Case("voice review generation", VoiceReviewGeneration);
        await Case("audio generations", AudioGenerations);
        foreach (var kind in new[] { "Vercel", "CustomGateway", "LocalVision" }) await Case("early resolved close " + kind, () => EarlyResolvedClose(kind));
        await Case("chat-completions null json", ChatNullJson);
        await Case("chat-completions malformed args", ChatMalformedArgs);
        await Case("chat-completions truncated", ChatTruncated);
        await Case("chat-completions closed", ChatClosed);
        await Case("shortcuts vercel whisper", VercelWhisperShortcuts);
        await Case("vercel catalog", VercelCatalog);
        await Case("vercel whisper", VercelWhisper);
        await Case("vercel built-ins", VercelBuiltIns);
        await Case("vercel stop", VercelStop);
        await Case("vercel failures", VercelFailures);
        await Case("vercel custom", VercelCustom);
        await Case("custom-gateway local server", LocalGatewayServer);
        await Case("chat-stream non-streaming", StreamNonStreaming);
        await Case("chat-stream json tools", StreamJsonTools);
        await Case("chat-stream terminal", StreamTerminal);
        await Case("chat-stream crlf", StreamCrlf);
        await Case("chat-stream same event", StreamSameEvent);
        await Case("chat-stream two calls", StreamTwoCalls);
        await Case("chat-stream refusals", StreamRefusals);
        await Case("chat-stream stop", StreamStop);
        await Case("chat-stream oversized", StreamOversized);
        await Case("chat-stream openrouter", () => StreamProvider(true));
        await Case("chat-stream vercel", () => StreamProvider(false));
        await Case("chat-stream refusal rules", Streams);
        await Case("custom-gateway urls", UrlTests);
        await Case("windows-extended-keys", ExtendedKeys);
        await Case("local-services metadata null", LocalMetadataNull);
        await Case("local-services discover malformed", LocalDiscoverMalformed);
        await Case("local-services transcribe errors", LocalTranscribeErrors);
        await Case("onboarding permission states", PermissionStates);
        await Case("onboarding openrouter voice", OpenRouterVoice);
        await Case("onboarding voice preparation", VoicePreparation);
        await Case("codex-protocol server lines", CodexLines);
        await Case("early Vercel pause", () => EarlyPause("Vercel"));
        await Case("early Vercel resumed", () => EarlyResumed("Vercel"));
        await Case("early Vercel late", () => EarlyLate("Vercel"));
        await Case("early CustomGateway pause", () => EarlyPause("CustomGateway"));
        await Case("early CustomGateway resumed", () => EarlyResumed("CustomGateway"));
        await Case("early CustomGateway late", () => EarlyLate("CustomGateway"));
        await Case("early traditional chinese", EarlyTraditional);
        await Case("early remote audio", EarlyRemote);
        await Case("subscription NoAccount", SubNoAccount);
        await Case("subscription Ephemeral", SubEphemeral);
        await Case("subscription QuietReuse", SubQuietReuse);
        await Case("subscription Effort", SubEffort);
        await Case("subscription PersistentResume", SubPersistentResume);
        await Case("subscription PersistentStart", SubPersistentStart);
        await Case("subscription PersistentFallback", SubPersistentFallback);
        await Case("subscription PersistentOldVersion", SubPersistentOldVersion);
        await Case("subscription AgentRetry", SubAgentRetry);
        await Case("subscription Hints", SubHints);
        await Case("subscription Identical", SubIdentical);
        await Case("subscription RemoteUrls", SubRemoteUrls);
        await Case("subscription Interrupted", SubInterrupted);
        await Case("subscription AfterInterrupt", SubAfterInterrupt);
        await Case("subscription Mark", SubMark);
        await Case("subscription VisionOnlyVoice", SubVisionOnlyVoice);
        await Case("subscription OtherCommands", SubOtherCommands);
        await Case("subscription Dropped", SubDropped);
        await Case("subscription Unavailable", SubUnavailable);
        await Case("subscription Oversized", SubOversized);
        await Case("subscription Segmentation", SubSegmentation);
        await Case("subscription Fast", SubFast);
        await Case("codex-protocol malformed", CodexMalformed);
        await Case("codex-protocol closed", CodexClosed);
        await Case("local-vision null json", LvNullJson);
        await Case("local-vision bad frames", LvBadFrames);
        await Case("local-vision closed", LvClosed);
        await Case("local-vision retry", LvRetry);
        await Case("local-vision second reject", LvSecondReject);
        await Case("ollama latest frame", OllamaLatestFrame);
        await Case("ollama hints", OllamaHints);
        await Case("ollama prompt context", OllamaPromptContext);
        await Case("ollama late hint", OllamaLateHint);
        await Case("ollama voice point", OllamaVoicePoint);
        await Case("ollama chinese", OllamaChinese);
        await Case("ollama thinking", OllamaThinking);
        await Case("ollama unsupported", OllamaUnsupported);
        await Case("ollama takeover", OllamaTakeover);
        await Case("local setup prefers", LocalSetupPrefers);
        await Case("local setup remote", LocalSetupRemote);
        await Case("local endpoints", LocalEndpoints);
        await Case("local identify", LocalIdentify);
        await Case("local studio point", LocalStudioPoint);
        await Case("local discovery stop", LocalDiscoveryStop);
        await Case("local speech builtin", LocalSpeechBuiltin);
        await Case("shortcuts localvision whisper", LvWhisperShortcuts);
        await Case("early LocalVision pause", () => EarlyPause("LocalVision"));
        await Case("early LocalVision resumed", () => EarlyResumed("LocalVision"));
        await Case("early LocalVision late", () => EarlyLate("LocalVision"));
        await Case("early retry", EarlyRetry);
        await Case("early bounded", EarlyBounded);
        await Case("subscription steer", SubSteer);
        await Case("codex pipe order", CodexPipeOrder);
        await Case("local minicpm streams", MiniStreams);
        await Case("local minicpm stop", MiniStopCapture);
        await Case("minicpm non-object", MiniNonObject);
        await Case("minicpm turns", MiniTurns);
        await Case("local-vision timeout and schema", LvTimeoutAndSchema);
        await Case("subscription overlap immediate", SubOverlapImmediate);
        await Case("codex-environment", CodexEnvironmentTests);
        await Case("codex-protocol", CodexProtocolTests);
        await Case("setup", SetupTests);
        await Case("control-guard map", ControlGuards);
        await Case("guard sharing", SharingRevoked);
        await Case("guard local detection", LocalDetection);
        await Case("guard exact pointing", ExactPointing);
        await Case("guard chinese pointing", ChinesePointing);
        await Case("guard chinese ambiguous", ChineseAmbiguous);
        await Case("guard centered buttons", CenteredButtons);
        await Case("guard approval once", ApprovalOnce);
        await Case("guard no pointer retry", NoPointerRetry);
        await Case("guard fresh patch", FreshPatch);
        await Case("guard no progress", NoProgress);
        await Case("guard late update", LateUpdate);
        await Case("guard cancellation", CancellationDiscards);
        await Case("guard open aliases", OpenAliasesWithoutReview);
        await Case("control-guard timeouts", AccessTimeout);
        await Case("uia metadata", UiaVisibleMetadata);
        await Case("uia compare", UiaComparesEntireControl);
        await Case("guard element", ElementTargetsAHint);
        await Case("uia set value", UiaWritesAValue);
        await Case("uia toggle", UiaTogglesAControl);
        await Case("uia read", UiaReadsAControl);
        await Case("uia stale", UiaRejectsStale);
        await Case("uia non-buttons", UiaNeverPressesNonButtons);
        await Case("uia malformed", UiaMalformed);
        await Case("uia cancelled", UiaKillsCancelled);
        await Case("uia bounded", UiaBounded);
        await Case("uia helper offline", UiaHelperOffline);
        await Case("uia takeover", UiaTakeoverBeforeInvoke);
        await Case("uia cancel during check", UiaCancelDuringCheck);
        await Case("core fast path", FastPath);
        await Case("core malformed", RejectMalformed);
        await Case("LiveMalformedJson", LiveMalformedJson);
        await Case("LiveCloseBeforeOpen", LiveCloseBeforeOpen);
        await Case("LiveAudioOutput", LiveAudioOutput);
        await Case("LiveQuietReuse", LiveQuietReuse);
        await Case("LiveInterruptQueued", LiveInterruptQueued);
        await Case("LiveReplaceQueued", LiveReplaceQueued);
        await Case("LiveErrorEvent", LiveErrorEvent);
        await Case("LiveMissingOutput", LiveMissingOutput);
        await Case("LiveTextOnly", LiveTextOnly);
        await Case("LiveMalformedArguments", LiveMalformedArguments);
        await Case("LiveInvalidLater", LiveInvalidLater);
        await Case("CoreColdRequest", CoreColdRequest);
        await Case("CoreFreshHint", CoreFreshHint);
        await Case("CoreSupersededPrompt", CoreSupersededPrompt);
        await Case("CoreCommittedPreview", CoreCommittedPreview);
        await Case("CoreVoiceInterruption", CoreVoiceInterruption);
        await Case("CoreReplacementSurvives", CoreReplacementSurvives);
        await Case("CoreTypedCorrection", CoreTypedCorrection);
        await Case("CoreEarlyCall", CoreEarlyCall);
        await Case("CorePreviewUploads", CorePreviewUploads);
        await Case("CoreReplayedIds", CoreReplayedIds);
        await Case("gemini SetupBlocks", GeminiSetupBlocks);
        await Case("gemini PairsControls", GeminiPairsControls);
        await Case("gemini AudioLookup", GeminiAudioLookup);
        await Case("gemini StaleCalls", GeminiStaleCalls);
        await Case("gemini StopLookups", GeminiStopLookups);
        await Case("gemini Video", GeminiVideo);
        await Case("gemini Router", GeminiRouter);
        await Case("gemini InvalidGroup", GeminiInvalidGroup);
        await Case("gemini Cancellation", GeminiCancellation);
        await Case("gemini StopFrames", GeminiStopFrames);
        await Case("gemini Refresh", GeminiRefresh);
        await Case("gemini Errors", GeminiErrors);
        await Case("gemini Fragments", GeminiFragments);
        await Case("gemini ReadOnce", GeminiReadOnce);
        await Case("gemini ReadLabel", GeminiReadLabel);
        await Case("gemini Keys", GeminiKeys);
        await Case("gemini Preview", GeminiPreview);
        await Case("gemini Repeat", GeminiRepeat);
        await Case("gemini FinalScroll", GeminiFinalScroll);
        await Case("gemini RouterExact", GeminiRouterExact);
        await Case("gemini Relocate", GeminiRelocate);
        await Case("gemini StopLabel", GeminiStopLabel);
        await Case("gemini MatchLabel", GeminiMatchLabel);
        await Case("gemini wire", WireTests);
        await Case("conversa ao vivo voz", ConversationVoice);
        await Case("conversa ao vivo ferramentas", ConversationTools);
        await Case("agent picker watch", PickerWatchChecks);
        await Case("desktop-demo recording", DemoRecording);
        await Case("speech", VoiceBlocks);
        await Case("i18n korean", KoreanFallback);
        await Case("i18n chinese", I18nTests);
        await Case("i18n prompts", ChinesePrompts);
        await Case("i18n notices", ProviderNotices);
        await Case("i18n static", StaticLocalization);
        await Case("i18n portuguese", PortugueseCatalog);
        await Case("local services and vision", LocalTests);
        await Case("shortcuts", ShortcutTests);
        await Case("languages", LanguageTests);
        await Case("languages chinese scripts", ChineseScripts);
        await Case("languages index", LanguageIndex);
        await Case("languages whisper tokens", WhisperTokens);
        await Case("providers defaults", GeminiDefaults);
        await Case("providers local voice", LocalVoiceOptIn);
        await Case("providers secrets", SecretsIndependent);
        await Case("providers key mixups", KeyMixups);
        await Case("providers catalogs", Catalogs);
        await Case("vercel credential", VercelCredential);
        await Case("custom gateway change", GatewayChange);
        await Case("custom environment key", CustomEnvironment);
        await Case("preferences file", StoredPreferences);
        await Case("visibility destroyed", ParkDestroyed);
        await Case("visibility watch", WatchPolls);
        await Case("visibility cleanup", WatchCleanup);
        await Case("visibility covered target", CoveredTarget);
        await Case("shortcuts named", NamedFoldersAndApps);
        await Case("shortcuts model", ModelShortcutsChecked);
        await Case("shortcuts platforms", PlatformChords);
        await Case("shortcuts pointer", PointerAndLiterals);
        await Case("shortcuts punctuation", SentencePunctuation);
        await Case("shortcuts little more", LittleMore);
        await Case("shortcuts aliases", OpenAliases);
        await Case("shortcuts unlisted", OpenRejectsUnlisted);
        await Case("languages ids", SupportedLanguageIds);
        await Case("languages localized shortcuts", LocalizedShortcuts);
        await Case("control-guard control map", ControlMapEligible);
        await Case("pointing", Ocr);
        await Case("review", ReviewTests);
        await Case("annotations", Annotations);
        await Case("chat completions", Chat);
        // Agent mode.
        await Case("agent mode", AgentMode);
        // The Markdown subset of the bar's replies.
        await Case("markdown", MarkdownRules);
        // The operator actions, the agent's hints and the test sandbox.
        await Case("operator", Operator);
        // The design tokens, fonts and the recent requests.
        await Case("theme tokens", ThemeTokens);
        await Case("recent requests", RecentRequests);
        // Cloud transcription by Groq or Gemini, the cloud filter and the fallback.
        await Case("cloud speech providers", CloudProviders);
        await Case("cloud speech filter", CloudGateCases);
        await Case("cloud speech fallback", SpeechRouterCases);
        // The volume mixer, master and per app.
        await Case("volume mixer", VolumeMixer);
        await Case("volume real mixer", VolumeRealMixer);
        await Case("volume action", VolumeAction);
        await Case("volume shortcuts", VolumeShortcuts);
    }
}
