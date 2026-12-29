using System.IO.Compression;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using TriKey.Core;

var passed = 0;
var failed = 0;

void Assert(bool condition, string name)
{
    if (condition)
    {
        passed++;
        Console.WriteLine($"[PASS] {name}");
    }
    else
    {
        failed++;
        Console.Error.WriteLine($"[FAIL] {name}");
    }
}

string SimulateTyping(IEngine engine, string keys)
{
    var buf = new StringBuilder();
    foreach (var ch in keys)
    {
        KeyEvent ev = ch switch
        {
            '\x08' => new KeyEvent(0x08, '\0'),
            '\n' => new KeyEvent(0x0D, '\0'),
            '\t' => new KeyEvent(0x09, '\0'),
            ' ' => new KeyEvent(0x20, ' '),
            _ => new KeyEvent(0, ch),
        };
        var res = engine.ProcessKey(ev);
        if (!res.Handled)
        {
            if (ch == '\x08')
            {
                if (buf.Length > 0) buf.Length--;
            }
            else
            {
                buf.Append(ch);
            }
        }
        else
        {
            var bs = Math.Min(res.BackspaceCount, buf.Length);
            buf.Length -= bs;
            buf.Append(res.CommitText);
        }
    }
    return buf.ToString();
}

// 1. ModeRouter
{
    var cfg = new AppConfig();
    var router = new ModeRouter(cfg, InputMode.EN);
    Assert(router.CurrentMode == InputMode.EN, "ModeRouter.Initial");
    Assert(router.Cycle() == InputMode.VI, "ModeRouter.Cycle_EN_to_VI");
    Assert(router.Cycle() == InputMode.ZH, "ModeRouter.Cycle_VI_to_ZH");
    Assert(router.Cycle() == InputMode.EN, "ModeRouter.Cycle_ZH_to_EN");

    Assert(router.OnForegroundAppChanged(@"C:\Program Files\WeChat\WeChat.exe") && router.CurrentMode == InputMode.ZH,
        "ModeRouter.AppAware_WeChat");
    Assert(router.OnForegroundAppChanged("winword") && router.CurrentMode == InputMode.VI,
        "ModeRouter.AppAware_CaseInsensitive");
    Assert(router.OnForegroundAppChanged("Code.exe") && router.CurrentMode == InputMode.EN,
        "ModeRouter.AppAware_VSCode");

    cfg.AppAwareMode = false;
    Assert(!router.OnForegroundAppChanged("WeChat.exe") && router.CurrentMode == InputMode.EN,
        "ModeRouter.AppAware_Disabled");
    Assert(ModeRouter.IsBrowserOrExcelProcess(@"C:\Program Files\Google\Chrome\Application\chrome.exe")
           && ModeRouter.IsBrowserOrExcelProcess("msedge")
           && ModeRouter.IsBrowserOrExcelProcess("EXCEL.EXE")
           && !ModeRouter.IsBrowserOrExcelProcess("notepad.exe")
           && !ModeRouter.IsBrowserOrExcelProcess(@"C:\foo\")
           && !ModeRouter.IsBrowserOrExcelProcess("   "),
        "ModeRouter.IsBrowserOrExcelProcess");
}

// 2. VietnameseEngine (Telex, VNI, VIQR, QuickTelex, SpellCheck, AutoRestore, Charsets, Macros)
{
    var vi = new VietnameseEngine(new ViSettings());
    Assert(SimulateTyping(vi, "vieejt nam ") == "việt nam ", "VI.Telex_VietNam");
    vi.Reset();
    Assert(SimulateTyping(vi, "ddoong duowng ") == "đông dương ", "VI.Telex_DongDuong");
    vi.Reset();
    Assert(SimulateTyping(vi, "nguwowif ") == "người ", "VI.Telex_Nguoi");
    vi.Reset();
    Assert(SimulateTyping(vi, "toans ") == "toán ", "VI.Telex_FreeTone");
    vi.Reset();
    Assert(SimulateTyping(vi, "hoaf ") == "hoà ", "VI.Telex_ModernTone");

    var oldTone = new VietnameseEngine(new ViSettings { ModernTone = false });
    Assert(SimulateTyping(oldTone, "hoaf ") == "hòa ", "VI.Telex_OldTone");

    vi.Reset();
    Assert(SimulateTyping(vi, "aaa ") == "aa ", "VI.Telex_DoubleKeyUndo_aa");
    vi.Reset();
    Assert(SimulateTyping(vi, "ddd ") == "dd ", "VI.Telex_DoubleKeyUndo_dd");
    vi.Reset();
    Assert(SimulateTyping(vi, "ww ") == "w ", "VI.Telex_DoubleKeyUndo_ww");
    vi.Reset();
    Assert(SimulateTyping(vi, "windows browser hello ") == "windows browser hello ", "VI.AutoRestore_EnglishWords");
    foreach (var word in new[]
    {
        "release", "delete", "delegate", "decrease", "recreate", "repeated", "relevance", "server",
        "address", "class", "classes", "coffee", "message", "password", "array", "error", "current",
        "override", "difference", "success", "process", "defense", "between",
    })
    {
        vi.Reset();
        var actual = SimulateTyping(vi, word + " ");
        if (actual != word + " ") Console.Error.WriteLine($"  mismatch: '{word}' -> '{actual}'");
        Assert(actual == word + " ", $"VI.AutoRestore_{word}");
    }
    vi.Reset();
    Assert(SimulateTyping(vi, "tieeng" + (char)8 + "s ") == "tiến ", "VI.Backspace_And_Retone");
    vi.Reset();
    Assert(SimulateTyping(vi, "hoaf" + (char)8 + "a ") == "hoa ", "VI.Backspace_DeletesToneVowel");
    vi.Reset();
    Assert(SimulateTyping(vi, "luww ") == "luw ", "VI.Telex_uww_PreservesU");
    vi.Reset();
    Assert(SimulateTyping(vi, "Ddawsk ddc ") == "Đắk đc ", "VI.SpellCheck_DakAndDeAbbr");

    var oldToneBs = new VietnameseEngine(new ViSettings { ModernTone = false });
    Assert(SimulateTyping(oldToneBs, "hoafn" + (char)8 + " ") == "hoà ", "VI.Backspace_OldTone_NoDrift");

    var quick = new VietnameseEngine(new ViSettings { QuickTelex = true });
    Assert(SimulateTyping(quick, "ccao ") == "chao ", "VI.QuickTelex_cc_ch");
    quick.Reset();
    Assert(SimulateTyping(quick, "nnayf ") == "ngày ", "VI.QuickTelex_nn_ng");

    var vni = new VietnameseEngine(new ViSettings { InputMethod = ViInputMethod.VNI });
    Assert(SimulateTyping(vni, "vie65t d9o6ng ") == "việt đông ", "VI.VNI_VietDong");

    var viqr = new VietnameseEngine(new ViSettings { InputMethod = ViInputMethod.VIQR });
    Assert(SimulateTyping(viqr, "vie^t. ") == "việt ", "VI.VIQR_Viet");

    var tcvn = new VietnameseEngine(new ViSettings { Charset = ViCharset.TCVN3 });
    var tcvnOut = SimulateTyping(tcvn, "vieejt ");
    Assert(tcvnOut != "việt " && tcvnOut.Length == "việt ".Length, "VI.Charset_TCVN3");

    var vniWin = new VietnameseEngine(new ViSettings { Charset = ViCharset.VNIWindows });
    var vniOut = SimulateTyping(vniWin, "vieejt ");
    Assert(vniOut.Contains("eä", StringComparison.Ordinal), "VI.Charset_VNIWindows");

    var macros = new Dictionary<string, string> { ["vn"] = "Việt Nam", ["tphcm"] = "Thành phố Hồ Chí Minh" };
    var macroEng = new VietnameseEngine(new ViSettings { MacroEnabled = true, MacroInEnglishMode = true }, macros);
    Assert(SimulateTyping(macroEng, "vn ") == "Việt Nam ", "VI.Macro_InVI");

    // EN mode macro only
    var sbEn = new StringBuilder();
    foreach (var ch in "tphcm ")
    {
        var ev = ch == ' ' ? new KeyEvent(0x20, ' ') : new KeyEvent(0, ch);
        var res = macroEng.ProcessMacroOnly(ev);
        if (!res.Handled) sbEn.Append(ch);
        else { sbEn.Length -= res.BackspaceCount; sbEn.Append(res.CommitText); }
    }
    Assert(sbEn.ToString() == "Thành phố Hồ Chí Minh ", "VI.Macro_InEnglishMode");
}

// 3. ChineseEngine (rime-ice, 9x5 grid, DP segmentation, S2T, smart punctuation, UserDB, external dict)
{
    var tempDir = Path.Combine(Path.GetTempPath(), "trikey-test-" + Guid.NewGuid().ToString("N"));
    Directory.CreateDirectory(tempDir);
    try
    {
        var userDb = Path.Combine(tempDir, "userdb.json");
        var extDir = Path.Combine(tempDir, "rime");
        Directory.CreateDirectory(extDir);
        File.WriteAllText(Path.Combine(extDir, "custom.dict.yaml"),
            "---\nname: custom\nversion: \"1\"\n...\n测试词\tce shi ci\t9999\n坏权重\thuai quan zhong\tNaN\n无穷\twu qiong\tInfinity\n\tmissing word\t10\n");

        var zhCfg = new ZhSettings { PageSize = 9, ExternalDictionaryDir = extDir };
        var zh = new ChineseEngine(zhCfg, userDb);

        zh.ProcessKey(new KeyEvent(0, 'd'));
        var dsCollapsed = zh.ProcessKey(new KeyEvent(0, 's'));
        Assert(dsCollapsed.Preedit == "ds" && dsCollapsed.Candidates.Count == 9 && dsCollapsed.Candidates[0].Text == "都是",
            "ZH.Abbreviation_ds_Collapsed9");

        var dsExpanded = zh.SetExpanded(true);
        Assert(dsExpanded.Candidates.Count == 45 && dsExpanded.TotalCandidates >= 45,
            "ZH.Abbreviation_ds_Expanded9x5");

        // Paging and Esc
        var page2 = zh.ProcessKey(new KeyEvent(0x22, '\0')); // PageDown
        Assert(page2.PageIndex == 1 && page2.Candidates.Count > 0, "ZH.Paging_PageDown");
        var esc = zh.ProcessKey(new KeyEvent(0x1B, '\0')); // Escape
        Assert(esc.Handled && esc.Preedit == "" && esc.CommitText == "", "ZH.Escape_Cancel");

        // Multi-syllable segmentation & Space commit
        foreach (var ch in "nihao") zh.ProcessKey(new KeyEvent(0, ch));
        var commit = zh.ProcessKey(new KeyEvent(0x20, ' '));
        Assert(commit.CommitText == "你好", "ZH.Segment_NiHao_SpaceCommit");

        // External dictionary loaded
        foreach (var ch in "ceshici") zh.ProcessKey(new KeyEvent(0, ch));
        var extRes = zh.ProcessKey(new KeyEvent(0x20, ' '));
        Assert(extRes.CommitText == "测试词", "ZH.ExternalYamlDictionary");

        // Smart punctuation (decimal 1.5 keeps '.', normal ',' and '.' after space become '，' and '。')
        var r1 = zh.ProcessKey(new KeyEvent(0, '1'));
        var rDot = zh.ProcessKey(new KeyEvent(0, '.'));
        var r5 = zh.ProcessKey(new KeyEvent(0, '5'));
        Assert(!r1.Handled && !rDot.Handled && !r5.Handled, "ZH.SmartPunctuation_Decimal_1_5");

        zh.ProcessKey(new KeyEvent(0x20, ' '));
        var rComma = zh.ProcessKey(new KeyEvent(0, ','));
        var rPeriod = zh.ProcessKey(new KeyEvent(0, '.'));
        Assert(rComma.CommitText == "，" && rPeriod.CommitText == "。", "ZH.SmartPunctuation_Chinese");

        // Traditional conversion (char + multi-char phrase)
        zhCfg.Traditional = true;
        foreach (var ch in "rengongzhineng") zh.ProcessKey(new KeyEvent(0, ch));
        var tradPhrase = zh.ProcessKey(new KeyEvent(0x20, ' '));
        Assert(tradPhrase.CommitText == "人工智慧", "ZH.Traditional_PhraseConversion");

        foreach (var ch in "laoban") zh.ProcessKey(new KeyEvent(0, ch));
        var tradLaoban = zh.ProcessKey(new KeyEvent(0x20, ' '));
        Assert(tradLaoban.CommitText == "老闆", "ZH.Traditional_LaobanConversion");
        zhCfg.Traditional = false;

        // Pin + Delete + Persistence across restart
        zh.ProcessKey(new KeyEvent(0, 'd'));
        zh.ProcessKey(new KeyEvent(0, 's'));
        zh.PinCandidate("但是", "ds");
        zh.DeleteCandidate("多少", "ds");
        zh.Reset();

        var zhReloaded = new ChineseEngine(zhCfg, userDb);
        zhReloaded.ProcessKey(new KeyEvent(0, 'd'));
        zhReloaded.ProcessKey(new KeyEvent(0, 's'));
        var reloadedDs = zhReloaded.SetExpanded(true);
        Assert(reloadedDs.Candidates[0].Text == "但是" && reloadedDs.Candidates[0].IsPinned, "ZH.UserDb_PinPersisted");
        Assert(!reloadedDs.Candidates.Any(c => c.Text == "多少"), "ZH.UserDb_DeletePersisted");

        // Null/malformed userdb entries do not crash startup
        File.WriteAllText(userDb, "[null, {\"Word\": null, \"Pinyin\": \"ds\"}]");
        var zhSafeUserDb = new ChineseEngine(zhCfg, userDb);
        Assert(zhSafeUserDb.GetUserEntries().Count == 0, "ZH.UserDb_SkipNullEntries");

        // Partial composition + Backspace commits composed text instead of discarding it
        foreach (var ch in "nihaonihao") zhSafeUserDb.ProcessKey(new KeyEvent(0, ch));
        zhSafeUserDb.SelectCandidate(1); // "你好" (5 letters consumed, leaving "nihao")
        for (var i = 0; i < 4; i++) zhSafeUserDb.ProcessKey(new KeyEvent(0x08, '\0'));
        var bsCommit = zhSafeUserDb.ProcessKey(new KeyEvent(0x08, '\0'));
        Assert(bsCommit.Handled && bsCommit.CommitText == "你好", "ZH.Backspace_CommitsPartialComposed");

        // Deleted DP segmented sentence stays deleted
        foreach (var ch in "nihaowomen") zhSafeUserDb.ProcessKey(new KeyEvent(0, ch));
        zhSafeUserDb.DeleteCandidate("你好我们", "nihaowomen");
        var afterDel = zhSafeUserDb.SetExpanded(false);
        Assert(!afterDel.Candidates.Any(c => c.Text == "你好我们"), "ZH.DP_DeletedSentenceStaysHidden");
        zhSafeUserDb.Reset();

        // ReloadDictionaries loads newly added external .dict.yaml files
        var countBefore = zhSafeUserDb.DictionaryCount;
        File.WriteAllText(Path.Combine(extDir, "extra.dict.yaml"), "---\n...\n新词典\txin ci dian\t8888\n");
        zhSafeUserDb.ReloadDictionaries();
        foreach (var ch in "xincidian") zhSafeUserDb.ProcessKey(new KeyEvent(0, ch));
        var reloadedCommit = zhSafeUserDb.ProcessKey(new KeyEvent(0x20, ' '));
        Assert(zhSafeUserDb.DictionaryCount == countBefore + 1 && reloadedCommit.CommitText == "新词典",
            "ZH.ReloadDictionaries");

        // ReloadDictionariesAsync loads updates off the caller thread safely
        File.WriteAllText(Path.Combine(extDir, "extra2.dict.yaml"), "---\n...\n异步词\tyi bu ci\t8888\n");
        await zhSafeUserDb.ReloadDictionariesAsync();
        foreach (var ch in "yibuci") zhSafeUserDb.ProcessKey(new KeyEvent(0, ch));
        var asyncCommit = zhSafeUserDb.ProcessKey(new KeyEvent(0x20, ' '));
        Assert(zhSafeUserDb.DictionaryCount == countBefore + 2 && asyncCommit.CommitText == "异步词",
            "ZH.ReloadDictionariesAsync");

        // RimeIceDownloader.ExtractArchive extracts *.dict.yaml safely (including trailing separator) and blocks Zip-Slip
        var rimeZip = Path.Combine(tempDir, "cn_dicts.zip");
        using (var z = ZipFile.Open(rimeZip, ZipArchiveMode.Create))
        {
            var e1 = z.CreateEntry("cn_dicts/sample.dict.yaml");
            using (var s = e1.Open()) { var b = Encoding.UTF8.GetBytes("---\n...\n样例\tyang li\t100\n"); s.Write(b, 0, b.Length); }
            var e2 = z.CreateEntry("README.md");
            using (var s = e2.Open()) { var b = Encoding.UTF8.GetBytes("ignore"); s.Write(b, 0, b.Length); }
        }
        var extractTarget = Path.Combine(tempDir, "rime-out");
        var stageDirWithSep = Path.Combine(tempDir, "rime-stage") + Path.DirectorySeparatorChar;
        var extractedCount = RimeIceDownloader.ExtractArchive(rimeZip, stageDirWithSep, extractTarget + Path.DirectorySeparatorChar);
        Assert(extractedCount == 1 && File.Exists(Path.Combine(extractTarget, "sample.dict.yaml"))
               && !File.Exists(Path.Combine(extractTarget, "README.md")),
            "ZH.RimeIceDownloader_ExtractValid");

        var rimeSlip = Path.Combine(tempDir, "rime-slip.zip");
        using (var z = ZipFile.Open(rimeSlip, ZipArchiveMode.Create))
        {
            var e = z.CreateEntry("../evil.dict.yaml");
            using var s = e.Open();
            var b = Encoding.UTF8.GetBytes("x");
            s.Write(b, 0, b.Length);
        }
        var rimeSlipBlocked = false;
        try { RimeIceDownloader.ExtractArchive(rimeSlip, Path.Combine(tempDir, "rime-stage2"), extractTarget); }
        catch (InvalidDataException) { rimeSlipBlocked = true; }
        Assert(rimeSlipBlocked, "ZH.RimeIceDownloader_BlockZipSlip");
    }
    finally
    {
        Directory.Delete(tempDir, recursive: true);
    }
}

// 4. ConfigManager
{
    var tempDir = Path.Combine(Path.GetTempPath(), "trikey-cfg-" + Guid.NewGuid().ToString("N"));
    Directory.CreateDirectory(tempDir);
    try
    {
        var cfgPath = Path.Combine(tempDir, "config.json");
        var mgr = new ConfigManager(cfgPath);
        var cfg = new AppConfig
        {
            Hotkey = "Alt+Z",
            DarkMode = false,
            Language = "en",
            WizardCompleted = true,
            BeepOnModeSwitch = true,
            ShowModeNotification = true,
            ShowSettingsOnStartup = true,
            SettingsExpanded = true,
            QuickToolsHotkey = "Alt+E",
            RecentQuickItems = ["❤️", "→"],
            Macros = new() { ["ko"] = "không" },
        };
        cfg.Vi.InputMethod = ViInputMethod.VNI;
        cfg.Vi.UseClipboardForUnicode = true;
        cfg.Zh.Traditional = true;
        mgr.Save(cfg);

        var loaded = mgr.Load();
        Assert(loaded.Hotkey == "Alt+Z" && !loaded.DarkMode && loaded.Language == "en"
               && loaded.WizardCompleted && loaded.BeepOnModeSwitch && loaded.ShowModeNotification
               && loaded.ShowSettingsOnStartup && loaded.SettingsExpanded
               && loaded.QuickToolsHotkey == "Alt+E" && loaded.RecentQuickItems.SequenceEqual(["❤️", "→"])
               && loaded.Macros["ko"] == "không" && loaded.Vi.InputMethod == ViInputMethod.VNI
               && loaded.Vi.UseClipboardForUnicode && loaded.Zh.Traditional,
            "ConfigManager.RoundTrip");

        File.WriteAllText(cfgPath, "{\"Hotkey\": null, \"QuickToolsHotkey\": null, \"RecentQuickItems\": [null, \"😀\"], \"Language\": null, \"Macros\": {\"a\": null}}");
        var sanitized = mgr.Load();
        Assert(sanitized.Hotkey == "Ctrl+Space" && sanitized.QuickToolsHotkey == "Ctrl+."
               && sanitized.RecentQuickItems.SequenceEqual(["😀"])
               && sanitized.Language == "vi" && sanitized.Macros.Count == 0,
            "ConfigManager.SanitizeNullFields");

        File.WriteAllText(cfgPath, "{ broken json");
        var recovered = mgr.Load();
        Assert(recovered.Hotkey == "Ctrl+Space" && File.Exists(cfgPath + ".bak"), "ConfigManager.CorruptBackup");
    }
    finally
    {
        Directory.Delete(tempDir, recursive: true);
    }
}

// 5. Localization & QuickToolsData
{
    var allLocalized = Localization.Keys.All(k =>
        Localization.Get(k, "vi") != k && Localization.Get(k, "en") != k);
    Assert(allLocalized && Localization.Keys.Count() >= 35, "Localization.AllKeysBiLingual");
    Assert(QuickToolsData.Emojis.Count >= 5 && QuickToolsData.Kaomojis.Count >= 4 && QuickToolsData.SpecialCharacters.Count >= 5,
        "QuickToolsData.Populated");
    Assert(QuickToolsData.Search("kaomoji").Contains("(❁´◡`❁)") && QuickToolsData.Search("shrug").Contains(@"¯\_(ツ)_/¯"),
        "QuickToolsData.Search_Kaomoji");
    Assert(QuickToolsData.Search("tim").Contains("❤️") && QuickToolsData.Search("tìm").Contains("❤️"),
        "QuickToolsData.Search_DiacriticInsensitive");
    Assert(QuickToolsData.Search("arrow").Contains("→") && QuickToolsData.Search("vnd").Contains("₫"),
        "QuickToolsData.Search_EnAndViKeywords");
    Assert(QuickToolsData.Search("can").FirstOrDefault() == "√" && QuickToolsData.Search("do").FirstOrDefault() == "°",
        "QuickToolsData.Search_ExactBeforePrefix");
    Assert(QuickToolsData.Search("   ").Count == 0, "QuickToolsData.Search_Empty");

    const string viSample = "Tiếng Việt Đẹp 123";
    var tcvnSample = TextConverter.UnicodeToTcvn(viSample);
    var vniSample = TextConverter.UnicodeToVni(viSample);
    Assert(TextConverter.TcvnToUnicode(tcvnSample) == "Tiếng Việt Đẹp 123", "TextConverter.TcvnRoundTrip");
    Assert(TextConverter.VniToUnicode(vniSample) == "Tiếng Việt Đẹp 123", "TextConverter.VniRoundTrip");
    Assert(TextConverter.StripVietnameseAccents(viSample) == "Tieng Viet Dep 123", "TextConverter.StripAccents");
    Assert(TextConverter.ToUpperCase("tiếng việt đ") == "TIẾNG VIỆT Đ"
           && TextConverter.ToLowerCase("TIẾNG VIỆT Đ") == "tiếng việt đ"
           && TextConverter.ToTitleCase("tiếng việt đẹp don't") == "Tiếng Việt Đẹp Don't"
           && TextConverter.StripVietnameseAccents("abc\uD800def") == "abc\uFFFDdef"
           && TextConverter.UnicodeToTcvn("tiếng".Normalize(NormalizationForm.FormD)) == TextConverter.UnicodeToTcvn("tiếng"),
        "TextConverter.LetterCaseAndMalformedSafe");
    Assert(TextConverter.ToTraditionalChinese("人工智能电脑") == "人工智慧電腦"
           && TextConverter.ToSimplifiedChinese("人工智慧電腦") == "人工智能电脑",
        "TextConverter.ChineseS2TAndT2S");
}

// 6. UpdateService (ParseVersion, IsNewer, ParseRelease, VerifySha256, ExtractExe, ApplyStagedUpdate)
{
    Assert(UpdateService.ParseVersion("v1.2.3") == new Version(1, 2, 3), "Update.ParseVersion_Valid");
    Assert(UpdateService.ParseVersion("1.2") == new Version(1, 2, 0), "Update.ParseVersion_TwoPart");
    Assert(UpdateService.ParseVersion("not-a-version") is null, "Update.ParseVersion_Invalid");
    Assert(UpdateService.IsNewer(new Version(1, 2, 4), new Version(1, 2, 3)), "Update.IsNewer_True");
    Assert(!UpdateService.IsNewer(new Version(1, 2, 3), new Version(1, 2, 3)), "Update.IsNewer_EqualFalse");

    var updater = new UpdateService("example-owner", "frm_trikey");
#if NETFRAMEWORK
    const string expectedArch = "net48";
#else
    var expectedArch = Environment.Is64BitProcess ? "win-x64" : "win-x86";
#endif
    var validJson = $$"""
    {
      "tag_name": "v1.2.0",
      "draft": false,
      "prerelease": false,
      "assets": [
        { "name": "TriKey-v1.2.0-{{expectedArch}}.zip", "browser_download_url": "https://github.com/example-owner/frm_trikey/releases/download/v1.2.0/TriKey-v1.2.0-{{expectedArch}}.zip" },
        { "name": "SHA256SUMS.txt", "browser_download_url": "https://github.com/example-owner/frm_trikey/releases/download/v1.2.0/SHA256SUMS.txt" }
      ]
    }
    """;
    Assert(updater.ParseRelease(validJson) is { Version.Major: 1, Version.Minor: 2 }, "Update.ParseRelease_Valid");

    var draftJson = validJson.Replace("\"draft\": false", "\"draft\": true");
    Assert(updater.ParseRelease(draftJson) is null, "Update.ParseRelease_SkipDraft");

    var ssrfJson = validJson.Replace("https://github.com/example-owner/frm_trikey/releases/download/", "https://evil.example.com/");
    Assert(updater.ParseRelease(ssrfJson) is null, "Update.ParseRelease_BlockUntrustedUrl");

    var traversalJson = validJson.Replace(
        $"https://github.com/example-owner/frm_trikey/releases/download/v1.2.0/TriKey-v1.2.0-{expectedArch}.zip",
        $"https://github.com/example-owner/frm_trikey/releases/download/../../evil/TriKey-v1.2.0-{expectedArch}.zip");
    Assert(updater.ParseRelease(traversalJson) is null, "Update.ParseRelease_BlockUrlTraversal");

    var encodedTraversalJson = validJson.Replace(
        $"https://github.com/example-owner/frm_trikey/releases/download/v1.2.0/TriKey-v1.2.0-{expectedArch}.zip",
        $"https://github.com/example-owner/frm_trikey/releases/download/v1..%2f..%2fevil/TriKey-v1.2.0-{expectedArch}.zip");
    Assert(updater.ParseRelease(encodedTraversalJson) is null, "Update.ParseRelease_BlockEncodedTraversal");

    var redirectUpdater = new UpdateService("example-owner", "frm_trikey",
        new HttpClient(new RedirectingHandler(new Uri("https://evil.example.com/payload.zip"))));
    var redirDir = Path.Combine(Path.GetTempPath(), "trikey-redir-" + Guid.NewGuid().ToString("N"));
    var redirectBlocked = false;
    try
    {
        var rel = updater.ParseRelease(validJson)!;
        await redirectUpdater.DownloadAsync(rel, redirDir);
    }
    catch (InvalidOperationException) { redirectBlocked = true; }
    finally
    {
        if (Directory.Exists(redirDir)) Directory.Delete(redirDir, recursive: true);
    }
    Assert(redirectBlocked, "Update.Download_BlockUntrustedRedirect");

    var tempDir = Path.Combine(Path.GetTempPath(), "trikey-upd-" + Guid.NewGuid().ToString("N"));
    Directory.CreateDirectory(tempDir);
    try
    {
        var goodZip = Path.Combine(tempDir, "TriKey-v1.2.0-net48.zip");
        using (var zip = ZipFile.Open(goodZip, ZipArchiveMode.Create))
        {
            foreach (var (name, content) in new[] { ("TriKey.exe", "FAKE-EXE-CONTENT"), ("TriKey.Core.dll", "FAKE-CORE-DLL"), ("TriKey.exe.config", "<configuration/>") })
            {
                var entry = zip.CreateEntry(name);
                using var s = entry.Open();
                var b = Encoding.UTF8.GetBytes(content);
                s.Write(b, 0, b.Length);
            }
        }

        var hash = Compat.Sha256Hex(File.ReadAllBytes(goodZip)).ToLowerInvariant();
        var sums = $"{hash}  TriKey-v1.2.0-net48.zip\n";
        Assert(UpdateService.VerifySha256(goodZip, sums, "TriKey-v1.2.0-net48.zip"), "Update.VerifySha256_Match");
        Assert(!UpdateService.VerifySha256(goodZip, "0000  TriKey-v1.2.0-net48.zip", "TriKey-v1.2.0-net48.zip"), "Update.VerifySha256_Mismatch");

        var extractDir = Path.Combine(tempDir, "extract");
        var extracted = UpdateService.ExtractExe(goodZip, extractDir + Path.DirectorySeparatorChar);
        Assert(File.Exists(extracted) && File.ReadAllText(extracted) == "FAKE-EXE-CONTENT"
               && File.Exists(Path.Combine(extractDir, "TriKey.Core.dll"))
               && File.Exists(Path.Combine(extractDir, "TriKey.exe.config")),
            "Update.ExtractExe_ValidTrailingSep");

        var slipZip = Path.Combine(tempDir, "slip.zip");
        using (var zip = ZipFile.Open(slipZip, ZipArchiveMode.Create))
        {
            var entry = zip.CreateEntry("../evil.exe");
            using var s = entry.Open();
            var b = Encoding.UTF8.GetBytes("x");
            s.Write(b, 0, b.Length);
        }
        var slipBlocked = false;
        try { UpdateService.ExtractExe(slipZip, extractDir); }
        catch (InvalidDataException) { slipBlocked = true; }
        Assert(slipBlocked, "Update.ExtractExe_BlockZipSlip");

        var targetExe = Path.Combine(tempDir, "TriKey.exe");
        var targetDll = Path.Combine(tempDir, "TriKey.Core.dll");
        File.WriteAllText(targetExe, "OLD");
        File.WriteAllText(targetDll, "OLD-DLL");
        UpdateService.ApplyStagedUpdate(extracted, targetExe);
        Assert(File.ReadAllText(targetExe) == "FAKE-EXE-CONTENT"
               && File.ReadAllText(targetExe + ".old") == "OLD"
               && File.ReadAllText(targetDll) == "FAKE-CORE-DLL"
               && File.ReadAllText(targetDll + ".old") == "OLD-DLL"
               && File.Exists(Path.Combine(tempDir, "TriKey.exe.config")),
            "Update.ApplyStagedUpdate");
    }
    finally
    {
        Directory.Delete(tempDir, recursive: true);
    }
}

// 7. StartupManager (Registry primary + Startup folder fallback + dotnet.exe protection)
{
    var tempDir = Path.Combine(Path.GetTempPath(), "trikey-startup-" + Guid.NewGuid().ToString("N"));
    Directory.CreateDirectory(tempDir);
    try
    {
        var fakeExe = Path.Combine(tempDir, "TriKey.exe");
        File.WriteAllText(fakeExe, "exe");
        var emptyDir = Path.Combine(tempDir, "empty");
        Directory.CreateDirectory(emptyDir);

        var renamedExe = Path.Combine(tempDir, "TriKey-1.0.exe");
        File.WriteAllText(renamedExe, "exe");
        Assert(StartupManager.ResolveExecutablePath(@"C:\Program Files\dotnet\dotnet.exe", emptyDir) is null,
            "Startup.RejectDotnetWithoutTriKeyExe");
        Assert(StartupManager.ResolveExecutablePath(@"C:\Program Files\dotnet\dotnet.exe", tempDir) == Path.GetFullPath(fakeExe),
            "Startup.ResolveFromBaseDirectory");
        Assert(StartupManager.ResolveExecutablePath(renamedExe, emptyDir) == Path.GetFullPath(renamedExe),
            "Startup.AcceptRenamedExe");

        string? regVal = null;
        var hasShortcut = false;
        var method1 = StartupManager.SetEnabled(true, fakeExe,
            p => regVal = p, () => regVal = null, () => regVal,
            _ => hasShortcut = true, () => hasShortcut = false);
        Assert(method1 == StartupMethod.Registry && regVal == fakeExe && !hasShortcut,
            "Startup.Enable_RegistryPrimary");

        // Fallback to Startup folder when Registry write is blocked and no conflicting Run key exists
        var method2 = StartupManager.SetEnabled(true, fakeExe,
            _ => throw new UnauthorizedAccessException("Policy blocked"),
            () => regVal = null,
            () => null,
            _ => hasShortcut = true,
            () => hasShortcut = false);
        Assert(method2 == StartupMethod.StartupFolder && hasShortcut,
            "Startup.Enable_FallbackToShortcut");

        // Fallback fails loudly if stale Run key points elsewhere and cannot be removed
        var staleConflictCaught = false;
        try
        {
            StartupManager.SetEnabled(true, fakeExe,
                _ => throw new UnauthorizedAccessException("Policy blocked"),
                () => throw new UnauthorizedAccessException("Cannot delete stale key"),
                () => "\"C:\\Old\\TriKey.exe\"",
                _ => hasShortcut = true,
                () => hasShortcut = false);
        }
        catch (AggregateException) { staleConflictCaught = true; }
        Assert(staleConflictCaught, "Startup.Enable_RejectsUndeletableStaleRunKey");

        // GetMethod detects Registry or StartupFolder fallback
        Assert(StartupManager.GetMethod(() => false, () => true) == StartupMethod.StartupFolder,
            "Startup.GetMethod_DetectsShortcutFallback");
        Assert(StartupManager.GetMethod(() => throw new UnauthorizedAccessException(), () => true) == StartupMethod.StartupFolder,
            "Startup.GetMethod_RegistryDeniedFallsBack");

        // Disable removes both Registry and Shortcut even if one throws
        var shortcutDeleted = false;
        var disableFailed = false;
        try
        {
            StartupManager.SetEnabled(false, fakeExe,
                _ => { }, () => throw new UnauthorizedAccessException("Reg locked"), () => null,
                _ => { }, () => shortcutDeleted = true);
        }
        catch (UnauthorizedAccessException) { disableFailed = true; }
        Assert(shortcutDeleted && disableFailed, "Startup.Disable_AttemptsBothTargets");

        var methodOff = StartupManager.SetEnabled(false, fakeExe,
            _ => { }, () => regVal = null, () => regVal,
            _ => { }, () => hasShortcut = false);
        Assert(methodOff == StartupMethod.Disabled && regVal is null && !hasShortcut,
            "Startup.Disable_ClearsBoth");
    }
    finally
    {
        Directory.Delete(tempDir, recursive: true);
    }
}

// 9. Ngosen-inspired VI enhancements (English lookalikes, elongated words, RetypeBuffer)
{
    var vi = new VietnameseEngine(new ViSettings());
    foreach (var lookalike in new[] { "diets", "hues", "liens", "miens", "techs", "tues", "yens", "eur" })
    {
        vi.Reset();
        Assert(SimulateTyping(vi, lookalike + " ") == lookalike + " ", $"VI.EnglishLookalike_{lookalike}");
    }

    vi.Reset();
    Assert(SimulateTyping(vi, "afaaa ") == "àaaa ", "VI.Elongated_afaaa");
    vi.Reset();
    Assert(SimulateTyping(vi, "ooiiii ") == "ôiiii ", "VI.Elongated_ooiiii");
    vi.Reset();
    var thereeeOut = SimulateTyping(vi, "thereee ");
    Assert(thereeeOut == "thereee ", $"VI.Elongated_English_thereee (got: '{thereeeOut}')");

    var retype = new RetypeBuffer();
    foreach (var ch in "tieengs vieetj") retype.NoteChar(ch);
    var res1 = retype.Replay(new ViSettings());
    Assert(res1 is { BackspaceCount: 12, Replacement: "ếng việt" }, "VI.RetypeBuffer_Basic");
    Assert(!retype.HasText, "VI.RetypeBuffer_ClearedAfterReplay");

    foreach (var ch in "hello world") retype.NoteChar(ch);
    Assert(retype.Replay(new ViSettings()) is null, "VI.RetypeBuffer_PlainEnglish_NoOp");

    foreach (var ch in "server tieengs") retype.NoteChar(ch);
    var res2 = retype.Replay(new ViSettings());
    Assert(res2 is { BackspaceCount: 5, Replacement: "ếng" },
        $"VI.RetypeBuffer_MixedEnglishAndVietnamese (got: {res2?.BackspaceCount}, '{res2?.Replacement}')");

    Assert(ModeRouter.IsTerminalOrCodeEditorProcess("WindowsTerminal.exe")
           && ModeRouter.IsTerminalOrCodeEditorProcess("Code.exe")
           && ModeRouter.IsTerminalOrCodeEditorProcess("Cursor.exe")
           && !ModeRouter.IsTerminalOrCodeEditorProcess("WINWORD.EXE"),
        "ModeRouter.IsTerminalOrCodeEditorProcess");

    var viMacro = new VietnameseEngine(new ViSettings(), new Dictionary<string, string> { ["ko"] = "không" });
    foreach (var ch in "ko") viMacro.ProcessKey(new KeyEvent(0, ch), allowMacro: false);
    var suppressed = viMacro.ProcessKey(new KeyEvent(0x20, ' '), allowMacro: false);
    Assert(!suppressed.Handled, "VI.MacroSuppressed_InTerminalOrIde");

    var viCtrl = new VietnameseEngine(new ViSettings());
    foreach (var ch in "tieengs") viCtrl.ProcessKey(new KeyEvent(0, ch));
    var toRaw = viCtrl.ToggleRawOrLock();
    Assert(toRaw.Handled && toRaw.BackspaceCount == 3 && toRaw.CommitText == "eengs", "VI.CtrlToggle_ToRaw");
    var toVi = viCtrl.ToggleRawOrLock();
    Assert(toVi.Handled && toVi.BackspaceCount == 5 && toVi.CommitText == "ếng", "VI.CtrlToggle_BackToVi");

    Assert(TextConverter.ConvertLegacyToUnicode("Vieät Nam") == "Việt Nam", "TextConverter.ConvertLegacy_VNI");
    Assert(TextConverter.ConvertLegacyToUnicode(TextConverter.UnicodeToTcvn("Tiếng Việt")) == "Tiếng Việt",
        "TextConverter.ConvertLegacy_TCVN3");
    Assert(TextConverter.ConvertLegacyToUnicode("Tiếng Việt") == "Tiếng Việt", "TextConverter.ConvertLegacy_Unicode");

    var vniRtf = @"{\rtf1\ansi{\fonttbl{\f0\fswiss VNI-Times;}}\f0\b Vie\'e4t Nam\b0}";
    var vniRtfOut = TextConverter.ConvertLegacyRtfToUnicode(vniRtf);
    Assert(vniRtfOut.Contains(@"\b Vi\u7879?t Nam\b0") && vniRtfOut.Contains("Times New Roman"), "TextConverter.ConvertLegacyRtf_VNI");

    var tcvnRtf = @"{\rtf1\ansi{\fonttbl{\f0\fswiss .VnTime;}}\f0\i Ti\'d5ng Vi\'d6t\i0}";
    var tcvnRtfOut = TextConverter.ConvertLegacyRtfToUnicode(tcvnRtf);
    Assert(tcvnRtfOut.Contains(@"\i Ti\u7871?ng Vi\u7879?t\i0") && tcvnRtfOut.Contains("Times New Roman"), "TextConverter.ConvertLegacyRtf_TCVN3");

    var uniRtf = @"{\rtf1\ansi{\fonttbl{\f0\fswiss Segoe UI;}}\f0\b Ti\u7871?ng Vi\u7879?t\b0}";
    Assert(TextConverter.ConvertLegacyRtfToUnicode(uniRtf) == uniRtf, "TextConverter.ConvertLegacyRtf_UnicodeUnchanged");

    // Portable Mode detection
    var portableDir = Path.Combine(Path.GetTempPath(), "TriKeyPortableTest_" + Guid.NewGuid().ToString("N"));
    Directory.CreateDirectory(portableDir);
    try
    {
        Assert(!AppDataPaths.IsPortable(portableDir), "Portable.FalseWithoutFlag");
        File.WriteAllText(Path.Combine(portableDir, "config.json"), "{}");
        Assert(!AppDataPaths.IsPortable(portableDir), "Portable.FalseWithConfigOnly");
        File.WriteAllText(Path.Combine(portableDir, "portable.flag"), "");
        Assert(AppDataPaths.IsPortable(portableDir) && AppDataPaths.GetDataDirectory(portableDir) == portableDir, "Portable.TrueWithFlag");

        var roPath = Path.Combine(portableDir, "ro_config.json");
        var roMgr = new ConfigManager(roPath);
        roMgr.Save(new AppConfig { Hotkey = "Ctrl+Space" });
        File.SetAttributes(roPath, FileAttributes.ReadOnly);
        roMgr.Save(new AppConfig { Hotkey = "Ctrl+Shift", WizardCompleted = true });
        var roLoaded = roMgr.Load();
        Assert(roLoaded.Hotkey == "Ctrl+Shift" && roLoaded.WizardCompleted, "ConfigManager.OverwriteReadOnly");
    }
    finally
    {
        foreach (var f in Directory.GetFiles(portableDir))
            File.SetAttributes(f, FileAttributes.Normal);
        Directory.Delete(portableDir, true);
    }

    // PhraseCorrector 2-4 word correction + case preservation
    var pc = new PhraseCorrector(Path.Combine(Path.GetTempPath(), "nonexistent_phrases_" + Guid.NewGuid().ToString("N") + ".txt"));
    Assert(pc.OnWordCommitted("sắp") is null && pc.OnWordCommitted("sếp") is { BackspaceCount: 7, Replacement: "sắp xếp" },
        "PhraseCorrector.Lowercase");
    pc.Reset();
    Assert(pc.OnWordCommitted("Sắp") is null && pc.OnWordCommitted("sếp") is { Replacement: "Sắp xếp" },
        "PhraseCorrector.TitleCase");
    pc.Reset();
    Assert(pc.OnWordCommitted("VÔ") is null && pc.OnWordCommitted("HÌNH") is null
        && pc.OnWordCommitted("CHUNG") is { Replacement: "VÔ HÌNH TRUNG" },
        "PhraseCorrector.AllCaps3Words");

    // Custom Keymap
    var customSettings = new ViSettings
    {
        InputMethod = ViInputMethod.Custom,
        CustomKeymap = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["acute"] = "q",
            ["grave"] = "f",
            ["hook"] = "r",
            ["tilde"] = "x",
            ["dot"] = "j",
            ["remove"] = "z",
            ["hat"] = "^",
            ["horn"] = "w",
            ["breve"] = "w",
            ["bar"] = "d",
        },
    };
    Assert(SimulateTyping(new VietnameseEngine(customSettings), "ddo^q ") == "đố ", "VI.CustomKeymap");

    // Restore Vietnamese sentence from raw keystrokes (E -> V)
    var restoredSentence = TextConverter.RestoreVietnameseFromRaw("Tooi ddang gox tieengs Vieejt, hello email.");
    Assert(restoredSentence == "Tôi đang gõ tiếng Việt, hello email.", $"TextConverter.RestoreSentence (got: '{restoredSentence}')");

    // PhraseCorrector persistence (SaveCustomRules / RemoveCustomRule)
    var customPhrasesPath = Path.Combine(Path.GetTempPath(), "trikey_phrases_" + Guid.NewGuid().ToString("N") + ".txt");
    try
    {
        var pcSave = new PhraseCorrector(customPhrasesPath);
        pcSave.AddRule("công ty abc", "Công ty ABC");
        pcSave.SaveCustomRules();
        var pcReload = new PhraseCorrector(customPhrasesPath);
        Assert(pcReload.CustomRules.TryGetValue("công ty abc", out var mapped) && mapped == "Công ty ABC",
            "PhraseCorrector.SaveAndReload");
        Assert(pcReload.RemoveCustomRule("công ty abc") && !pcReload.CustomRules.ContainsKey("công ty abc"),
            "PhraseCorrector.RemoveCustomRule");
    }
    finally
    {
        if (File.Exists(customPhrasesPath)) File.Delete(customPhrasesPath);
    }

    // TypingStats record & persist
    var statsPath = Path.Combine(Path.GetTempPath(), "trikey_stats_" + Guid.NewGuid().ToString("N") + ".json");
    try
    {
        var stats = new TypingStats(statsPath);
        stats.RecordWord(InputMode.VI);
        stats.RecordWord(InputMode.ZH);
        stats.RecordWord(InputMode.EN);
        stats.RecordCorrection();
        stats.SaveIfDirty();
        var reloadedStats = new TypingStats(statsPath).Snapshot();
        Assert(reloadedStats.WordsVi == 1 && reloadedStats.WordsZh == 1 && reloadedStats.WordsEn == 1 && reloadedStats.Corrections == 1,
            "TypingStats.PersistAndReload");
    }
    finally
    {
        if (File.Exists(statsPath)) File.Delete(statsPath);
    }

    // BackupService Export & Import
    var srcBackupDir = Path.Combine(Path.GetTempPath(), "TriKeyBackupSrc_" + Guid.NewGuid().ToString("N"));
    var dstBackupDir = Path.Combine(Path.GetTempPath(), "TriKeyBackupDst_" + Guid.NewGuid().ToString("N"));
    var zipPath = Path.Combine(Path.GetTempPath(), "TriKeyBackup_" + Guid.NewGuid().ToString("N") + ".zip");
    Directory.CreateDirectory(srcBackupDir);
    try
    {
        File.WriteAllText(Path.Combine(srcBackupDir, "config.json"), "{\"Language\":\"en\"}");
        File.WriteAllText(Path.Combine(srcBackupDir, "phrases.txt"), "abc => xyz");
        int exported = BackupService.ExportBackup(zipPath, srcBackupDir);
        int imported = BackupService.ImportBackup(zipPath, dstBackupDir);
        Assert(exported == 2 && imported == 2
            && File.ReadAllText(Path.Combine(dstBackupDir, "config.json")).Contains("\"en\"")
            && File.ReadAllText(Path.Combine(dstBackupDir, "phrases.txt")).Contains("abc => xyz"),
            "BackupService.ExportAndImport");
    }
    finally
    {
        if (Directory.Exists(srcBackupDir)) Directory.Delete(srcBackupDir, true);
        if (Directory.Exists(dstBackupDir)) Directory.Delete(dstBackupDir, true);
        if (File.Exists(zipPath)) File.Delete(zipPath);
    }

    var viDate = new VietnameseEngine(new ViSettings(), new Dictionary<string, string>
    {
        ["dt"] = "$DATE $TIME",
    });
    var dateOut = SimulateTyping(viDate, "dt ");
    Assert(dateOut.Length == "dd/MM/yyyy HH:mm:ss ".Length && dateOut[2] == '/' && dateOut[5] == '/' && dateOut[13] == ':',
        "VI.Macro_DateTimeTokens");

    var parsedMacros = MacroFileHelper.Parse(";DO NOT DELETE THIS LINE*** version=1 ***\n# comment\nko:không\ndc=được\ncv\tcông việc\n");
    Assert(parsedMacros.Count == 3 && parsedMacros["ko"] == "không" && parsedMacros["dc"] == "được" && parsedMacros["cv"] == "công việc",
        "MacroFileHelper.Parse_UniKeyAndEvKeyFormat");
    var roundTripped = MacroFileHelper.Parse(MacroFileHelper.Format(parsedMacros));
    Assert(roundTripped.Count == 3 && roundTripped["ko"] == "không", "MacroFileHelper.RoundTrip");

    var viTeencode = new VietnameseEngine(new ViSettings { Teencode = true });
    Assert(SimulateTyping(viTeencode, "zaayj ") == "zậy ", "VI.Teencode_zay");
    viTeencode.Reset();
    Assert(SimulateTyping(viTeencode, "fair ") == "fải ", "VI.Teencode_fai");
    viTeencode.Reset();
    Assert(SimulateTyping(viTeencode, "ddag ") == "đag ", "VI.Teencode_dag");
    var viTeencodeFjwz = new VietnameseEngine(new ViSettings { Teencode = true, AllowFJWZ = true });
    Assert(SimulateTyping(viTeencodeFjwz, "was ") == "wá ", "VI.Teencode_was");

    var viLatex = new VietnameseEngine(new ViSettings { LatexSymbols = true });
    Assert(SimulateTyping(viLatex, "\\alpha ") == "α ", "VI.Latex_alpha");
    viLatex.Reset();
    Assert(SimulateTyping(viLatex, "\\sum ") == "∑ ", "VI.Latex_sum");
    viLatex.Reset();
    Assert(SimulateTyping(viLatex, "\\leq ") == "≤ ", "VI.Latex_leq");
    viLatex.Reset();
    Assert(SimulateTyping(viLatex, "\\unknown ") == "\\unknown ", "VI.Latex_UnknownUnchanged");

    var viCap = new VietnameseEngine(new ViSettings { AutoCapitalize = true });
    Assert(SimulateTyping(viCap, "chao. banj") == "chao. Bạn", "VI.AutoCapitalize_AfterPeriodSpace");
    viCap.Reset();
    Assert(SimulateTyping(viCap, "chao\nbanj") == "chao\nBạn", "VI.AutoCapitalize_AfterEnter");
    viCap.Reset();
    Assert(SimulateTyping(viCap, "1.5 kg") == "1.5 kg", "VI.AutoCapitalize_SkipsDecimal");

    var viCapSpace = new VietnameseEngine(new ViSettings { AutoCapitalize = true, AutoSpaceAfterPunctuation = true });
    Assert(SimulateTyping(viCapSpace, "chaof.banj") == "chào. Bạn", "VI.AutoSpaceAndCap_AfterPeriod");
    viCapSpace.Reset();
    Assert(SimulateTyping(viCapSpace, "mootj,hai") == "một, hai", "VI.AutoSpace_AfterComma");
    viCapSpace.Reset();
    Assert(SimulateTyping(viCapSpace, "1.5") == "1.5", "VI.AutoSpace_SkipsDecimal");

    var viShort = new VietnameseEngine(new ViSettings { ShortTyping = true });
    Assert(SimulateTyping(viShort, "khoog ") == "không ", "VI.ShortTyping_khoog");
    viShort.Reset();
    Assert(SimulateTyping(viShort, "saks ") == "sách ", "VI.ShortTyping_saks");
    viShort.Reset();
    Assert(SimulateTyping(viShort, "zuowcj ") == "được ", "VI.ShortTyping_zuowcj");
    viShort.Reset();
    Assert(SimulateTyping(viShort, "fair ") == "phải ", "VI.ShortTyping_fair");

    var viShortVni = new VietnameseEngine(new ViSettings { InputMethod = ViInputMethod.VNI, ShortTyping = true });
    Assert(SimulateTyping(viShortVni, "zuo7c5 ") == "được ", "VI.ShortTyping_VNI_zuo7c5");

    var viTypo = new VietnameseEngine(new ViSettings { TypoCorrection = true });
    Assert(SimulateTyping(viTypo, "phmis ") == "phím ", "VI.TypoCorrection_phmis");
    viTypo.Reset();
    Assert(SimulateTyping(viTypo, "phmi ") == "phim ", "VI.TypoCorrection_phmi");
    viTypo.Reset();
    Assert(SimulateTyping(viTypo, "affair ") == "affair ", "VI.TypoCorrection_PreservesEnglish");

    var viSlip = new VietnameseEngine(new ViSettings { SpaceSlipCorrection = true });
    Assert(SimulateTyping(viSlip, "truowc sddi ") == "trước đi ", "VI.SpaceSlip_Early_truowc_sddi");
    viSlip.Reset();
    Assert(SimulateTyping(viSlip, "lamfv ieecj ") == "làm việc ", "VI.SpaceSlip_Late_lamfv_ieecj");
    viSlip.Reset();
    Assert(SimulateTyping(viSlip, "muoon s ") == "muốn ", "VI.SpaceSlip_SingleToneKey");

    vi.Reset();
    Assert(SimulateTyping(vi, "muon " + (char)8 + "os ") == "muốn ", "VI.Rehydrate_MuonSpaceBackspace_os");
    vi.Reset();
    Assert(SimulateTyping(vi, "muon d" + (char)8 + (char)8 + "os ") == "muốn ", "VI.Rehydrate_UnfinishedNextWord_Backspace");
    vi.Reset();
    Assert(SimulateTyping(vi, "nguoi " + (char)8 + "wf ") == "người ", "VI.Rehydrate_NguoiSpaceBackspace_wf");
    var viNoRestore = new VietnameseEngine(new ViSettings { AutoRestore = false });
    Assert(SimulateTyping(viNoRestore, "nhuongs " + (char)8 + "w ") == "nhướng ", "VI.Rehydrate_NhuongsSpaceBackspace_w");
    vi.Reset();
    Assert(SimulateTyping(vi, "muon  " + (char)8 + (char)8 + "os ") == "muốn ", "VI.Rehydrate_DoubleSpaceBackspace");
    vi.Reset();
    Assert(SimulateTyping(vi, "server " + (char)8 + (char)8 + " ") == "serve ", "VI.Rehydrate_AutoRestoredEnglish");

    var viTypoPersistSettings = new ViSettings { TypoCorrection = true };
    var viTypoPersist1 = new VietnameseEngine(viTypoPersistSettings);
    Assert(SimulateTyping(viTypoPersist1, "phmis " + (char)8 + " ") == "phmis ", "VI.UndoAutoCorrect_And_AdaptiveSuppression");
    var viTypoPersist2 = new VietnameseEngine(viTypoPersistSettings);
    Assert(SimulateTyping(viTypoPersist2, "phmis ") == "phmis ", "VI.PersistentSuppression_SurvivesNewEngine");
    viTypo.Reset();
    Assert(SimulateTyping(viTypo, "nguowig ") == "người ", "VI.TypoCorrection_QwertyNeighbor");
    viTypo.Reset();
    Assert(SimulateTyping(viTypo, "banu ") == "banu ", "VI.BigramDisambiguation_AmbiguousAloneStaysRaw");
    viTypo.Reset();
    Assert(SimulateTyping(viTypo, "keets banu ") == "kết bạn ", "VI.BigramDisambiguation_KetBan");

    var viLearnSettings = new ViSettings { TypoCorrection = true };
    var viLearn = new VietnameseEngine(viLearnSettings);
    SimulateTyping(viLearn, "tinhf banj ");
    viLearn.Reset();
    SimulateTyping(viLearn, "tinhf banj ");
    viLearn.Reset();
    Assert(SimulateTyping(viLearn, "banu ") == "banu ", "VI.LearnedBigram_AmbiguousAloneStaysRaw");
    viLearn.Reset();
    Assert(SimulateTyping(viLearn, "tinhf banu ") == "tình bạn ", "VI.LearnedBigram_TinhBan");

    vi.Reset();
    Assert(SimulateTyping(vi, "fooBar ") == "fooBar ", "VI.ContextLock_CamelCase_fooBar");
    vi.Reset();
    Assert(SimulateTyping(vi, "www.") == "www.", "VI.ContextLock_UrlPrefix_www");
    vi.Reset();
    Assert(SimulateTyping(vi, "tuans@gmail.com ") == "tuans@gmail.com ", "VI.ContextLock_Email_tuans");
    vi.Reset();
    Assert(SimulateTyping(vi, "app.exe ") == "app.exe ", "VI.EnglishLookalike_exe");
    foreach (var tech in new[] { "ux", "ios", "macos", "bios", "webp", "pwsh", "wget", "bool", "await", "docs", "apps", "docker", "redis", "docx", "xlsx" })
    {
        vi.Reset();
        Assert(SimulateTyping(vi, tech + " ") == tech + " ", $"VI.EnglishLookalike_{tech}");
    }
    vi.Reset();
    Assert(SimulateTyping(vi, "gif tar ") == "gì tả ", "VI.PreservesRealViWords_gif_tar");

    var viShortLog = new VietnameseEngine(new ViSettings { ShortTyping = true });
    Assert(SimulateTyping(viShortLog, "ddocj log ") == "đọc log ", "VI.ShortTyping_PreservesLog");
    viShortLog.Reset();
    Assert(SimulateTyping(viShortLog, "bug tag zip ") == "bug tag zip ", "VI.ShortTyping_PreservesShortTechWords");

    Assert(ModeRouter.IsTerminalProcess("WindowsTerminal.exe") && !ModeRouter.IsTerminalProcess("Code.exe"),
        "ModeRouter.IsTerminalProcess");

    var vim = new VimModeTracker();
    Assert(!vim.IsNormalOrCommandMode, "VimModeTracker.InitialInsert");
    vim.OnKey(0x1B, '\0', false);
    Assert(vim.IsNormalOrCommandMode, "VimModeTracker.EscEntersNormal");
    vim.OnKey(0, 'd', false);
    vim.OnKey(0, 'd', false);
    Assert(vim.IsNormalOrCommandMode, "VimModeTracker.StayNormalOnDd");
    vim.OnKey(0, 'i', false);
    Assert(!vim.IsNormalOrCommandMode, "VimModeTracker.IEntersInsert");
}

Console.WriteLine($"\nSummary: {passed} passed, {failed} failed.");
return failed == 0 ? 0 : 1;

sealed class RedirectingHandler(Uri finalUri) : HttpMessageHandler
{
    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        request.RequestUri = finalUri;
        return Task.FromResult(new HttpResponseMessage(System.Net.HttpStatusCode.OK)
        {
            RequestMessage = request,
            Content = new ByteArrayContent(Encoding.UTF8.GetBytes("evil")),
        });
    }
}
