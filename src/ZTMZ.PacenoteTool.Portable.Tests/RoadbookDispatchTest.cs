using Neo.IronLua;
using System.Reflection;
using System.Text.Json;
using Xunit;
using ZTMZ.PacenoteTool.Base;
using ZTMZ.PacenoteTool.Base.Game;
using ZTMZ.PacenoteTool.WebDashboard;

namespace ZTMZ.PacenoteTool.Portable.Tests;

public sealed class RoadbookDispatchTest
{
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void BrowserFramesCarryAndClearThePreStartAdvisory(bool fullScene)
    {
        var serialize = typeof(WebDashboardServer).GetMethod("CreateBrowserLuaTelemetryContext",
            BindingFlags.NonPublic | BindingFlags.Static)!;
        var context = new GameContext();
        foreach (var warning in new[] { "Default stage notes\nRSF Launcher → My Pacenotes", "" })
        {
            context.PacenoteSourceWarning = warning;
            var payload = serialize.Invoke(null, [new GameData(), context, fullScene]);
            var wire = JsonSerializer.SerializeToElement(payload);
            Assert.Equal(warning, wire.GetProperty("PacenoteSourceWarning").GetString());
        }
    }

    [Theory]
    [InlineData(false, "script")]
    [InlineData(true, "script")]
    [InlineData(false, "live")]
    [InlineData(true, "live")]
    public void ConnectorSettingAppliesToNotesAndModifiersWithoutChangingTheSource(bool serialized, string source)
    {
        using var db = new Microsoft.Data.Sqlite.SqliteConnection(new Microsoft.Data.Sqlite.SqliteConnectionStringBuilder
        {
            DataSource = Path.Combine(AppContext.BaseDirectory, "TestData", "official-data.zdb"),
            Mode = Microsoft.Data.Sqlite.SqliteOpenMode.ReadOnly
        }.ToString());
        db.Open();
        using var query = db.CreateCommand();
        query.CommandText = "SELECT filename, id FROM pacenote_filenames";
        using var rows = query.ExecuteReader();
        var ids = new Dictionary<string, int>();
        while (rows.Read()) ids.Add(rows.GetString(0), rows.GetInt32(1));

        using var lua = new Lua();
        var env = Load(lua);
        var context = new GameContext();
        var call = Call("6_left", 100) with
        {
            Source = source, GroupId = source == "live" ? "acr-1" : "",
            Tokens = [new("6_left", ["long", "into"]), new("detail_and", []),
                new("onto", ["2_right", "detail_into", "dont_cut"]), new("custom_and", [])]
        };
        context.DispatchPacenote(call, true, ids);
        Render(env, context, serialized);
        Assert.Equal("6_left,long,2_right,dont_cut,custom_and", (string)env.CallMember("displayedTokens")[0]);
        Assert.Equal(call.DispatchId, context.CurrentPacenote.DispatchId);
        Assert.Equal(call.GroupId, context.CurrentPacenote.GroupId);

        context.DispatchPacenote(Call("and", 200) with { Tokens = [new("and", ["detail_onto"])] }, true, ids);
        Assert.Equal(call.DispatchId, Assert.Single(context.RecentPacenotes).DispatchId);

        context.CurrentPacenote = PacenotePlaybackSnapshot.Empty;
        Render(env, context, serialized);
        context.DispatchPacenote(call, false, ids);
        Assert.Same(call, context.CurrentPacenote);
        Render(env, context, serialized);
        Assert.Equal("6_left,long,into,detail_and,onto,2_right,detail_into,dont_cut,custom_and",
            (string)env.CallMember("displayedTokens")[0]);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void DifferentCallsWithinOneSecondAreBothDisplayed(bool serialized)
    {
        using var lua = new Lua();
        var env = Load(lua);
        var context = new GameContext();
        context.CurrentPacenote = Call("6_left", 100);
        Render(env, context, serialized);
        context.CurrentPacenote = Call("2_right", 500);
        Render(env, context, serialized);
        Assert.Equal("6_left|2_right", (string)env.CallMember("displayedTokens")[0]);
        Render(env, context, serialized);
        Assert.Equal("6_left|2_right", (string)env.CallMember("displayedTokens")[0]);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void CallsBetweenFramesAreRetainedAndResetClearsThem(bool serialized)
    {
        using var lua = new Lua();
        var env = Load(lua);
        var context = new GameContext();
        context.CurrentPacenote = Call("6_left", 100);
        context.CurrentPacenote = Call("2_right", 200);
        context.CurrentPacenote = Call("crest", 300);
        Render(env, context, serialized);
        Assert.Equal("6_left|2_right|crest", (string)env.CallMember("displayedTokens")[0]);
        Render(env, context, serialized);
        Assert.Equal("6_left|2_right|crest", (string)env.CallMember("displayedTokens")[0]);
        context.CurrentPacenote = PacenotePlaybackSnapshot.Empty;
        Render(env, context, serialized);
        Assert.Equal("", (string)env.CallMember("displayedTokens")[0]);
        context.CurrentPacenote = Call("jump", 400);
        Render(env, context, serialized);
        Assert.Equal("jump", (string)env.CallMember("displayedTokens")[0]);
    }

    [Fact]
    public void RetentionIsBoundedAndPreviouslyPublishedWindowsDoNotChange()
    {
        using var lua = new Lua();
        var env = Load(lua);
        var context = new GameContext { CurrentPacenote = Call("first", 0) };
        var saved = context.RecentPacenotes;
        Render(env, context, false);
        for (var i = 0; i < 100; i++) context.CurrentPacenote = Call($"call{i}", i);
        Assert.Single(saved);
        Assert.Equal("first", saved[0].Tokens[0].Token);
        Assert.Equal(32, context.RecentPacenotes.Count);
        // A renderer that fell behind still catches up to the retained window.
        Render(env, context, false);
        Assert.Equal("call96|call97|call98|call99", (string)env.CallMember("displayedTokens")[0]);
        context.CurrentPacenote = context.CurrentPacenote;
        Render(env, context, false);
        Assert.Equal("call96|call97|call98|call99", (string)env.CallMember("displayedTokens")[0]);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void GroupedCallsAccumulateWithoutLosingOrdinaryCalls(bool serialized)
    {
        using var lua = new Lua();
        var env = Load(lua);
        var context = new GameContext();
        var first = Call("6_left", 100) with { GroupId = "acr-1" };
        context.CurrentPacenote = first;
        Render(env, context, serialized);
        context.CurrentPacenote = Call("6_left", 100) with
        {
            GroupId = "acr-1", Tokens = [new("6_left", []), new("long", [])]
        };
        context.CurrentPacenote = Call("2_right", 100);
        Render(env, context, serialized);
        Assert.Equal("6_left,long|2_right", (string)env.CallMember("displayedTokens")[0]);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ModifierColumnsStayWithTheirOwnerAndFadeWithHistory(bool serialized)
    {
        using var lua = new Lua();
        var env = Load(lua, CaptureDrawing);
        var context = new GameContext();
        context.CurrentPacenote = Call("5_left", 100) with
        {
            GroupedModifiers = true,
            Tokens = [new("caution", []) { IsPrefix = true }, new("care", []) { IsPrefix = true },
                new("5_left", ["dont_cut", "tightens_to_2"]), new("4_right", ["long"])]
        };
        Render(env, context, serialized);
        Assert.Equal("5_left,4_right", (string)env.CallMember("displayedTokens")[0]);
        env.DoChunk("""
            local images, labels = captureRow(false, true, 320)
            local prefix, prefix2, owner, suffix, suffix2, nextOwner, last = table.unpack(images)
            assert(#images == 7 and prefix.name == 'caution' and prefix2.name == 'care')
            assert(owner.name == '5_left' and nextOwner.name == '4_right')
            assert(suffix.name == 'dont_cut' and suffix2.name == 'tightens_to_2' and last.name == 'long')
            assert(prefix.right <= owner.left and owner.right <= suffix.left)
            assert(prefix.bottom <= prefix2.top and suffix.bottom <= suffix2.top)
            assert(suffix.right <= nextOwner.left and nextOwner.right <= last.left)
            assert(owner.size > prefix.size * 2 and nextOwner.size > last.size * 2)
            assert(#labels == 2 and labels[1] == 'caution · care · left five · dont cut · tightens to 2')
            assert(labels[2] == '4 right · long')
            local compactImages, compactLabels = captureRow(false, true, 130)
            assert(#compactImages == 7 and compactLabels[1] == 'left five')
            """, "grouped-icons.lua");

        context.CurrentPacenote = Call("crest", 200);
        Render(env, context, serialized);
        env.DoChunk("""
            local images, labels = captureRow(true, false, 240)
            assert(#labels == 0 and #images == 7 * 12)
            for i = 1, #images, 7 do
                assert(images[i].name == 'caution' and images[i+2].name == '5_left')
                assert(images[i].opacity == images[i+2].opacity and images[i].opacity == images[i+4].opacity)
                if i > 1 then assert(images[i].opacity > images[i-7].opacity) end
            end
            """, "grouped-history.lua");
    }

    [Fact]
    public void DenseStacksAndUnknownBadgesStayInsideTheirRowAndUnflaggedCallsStayFlat()
    {
        using var lua = new Lua();
        var env = Load(lua, CaptureDrawing);
        var context = new GameContext();
        context.CurrentPacenote = Call("5_left", 100) with
        {
            GroupedModifiers = true,
            Tokens = [new("custom_call", []) { IsPrefix = true },
                new("5_left", Enumerable.Repeat("long", 9).ToArray()), new("care", []) { IsPrefix = true }]
        };
        Render(env, context, false);
        Assert.Equal("5_left,care", (string)env.CallMember("displayedTokens")[0]);
        env.DoChunk("""
            local images, labels = captureRow(false, false, 175)
            assert(#labels == 1 and labels[1] == 'custom call')
            assert(#images == 11 and images[1].name == '5_left' and images[11].name == 'care')
            for i = 2, 10 do
                assert(images[i].left >= images[1].right and images[i].right <= images[11].left)
                assert(images[i].bottom <= images[1].bottom)
                if i > 2 then assert(images[i-1].bottom <= images[i].top) end
            end
            """, "dense-badges.lua");

        context.CurrentPacenote = Call("5_left", 200) with
        {
            Tokens = [new("caution", []) { IsPrefix = true }, new("5_left", ["dont_cut", "tightens_to_2"])]
        };
        Render(env, context, false);
        env.DoChunk("""
            local images, labels = captureRow(false, true, 320)
            assert(#labels == 4 and #images == 4)
            for i = 2, 4 do assert(images[i].size == images[1].size and images[i].top == images[1].top) end
            """, "flat-icons.lua");
    }

    private const string CaptureDrawing = """
        local images, labels
        local gfx = {
            CreateFont = function() return {} end,
            CreateSolidBrush = function(r,g,b,a) return a end,
            DrawImage = function(image, left, top, right, bottom, opacity)
                table.insert(images, { name = image, left = left, right = right, top = top, bottom = bottom,
                    size = right - left, opacity = opacity })
            end,
            MeasureString = function(font, size, text) return { X = #text * size / 2 } end,
            DrawText = function(font, size, brush, x, y, text) table.insert(labels, text) end,
            ClipRegionStart = function() end,
            ClipRegionEnd = function() end
        }
        args.Graphics = gfx
        args.Self.ResolvePacenoteDisplayName = function(t) return t == '5_left' and 'left five' or t end
        args.Self.ImageResources = {}
        for _, name in ipairs({'caution','care','5_left','dont_cut','tightens_to_2','4_right','long'}) do
            args.Self.ImageResources['pacenote@' .. name] = name
        end
        onInit(args)
        function captureRow(previous, showLabels, width)
            images, labels = {}, {}
            if previous then
                drawHistoryRow(gfx, args.Self, history[1], 0, 0, width, 100, 0, 100, 1, true, showLabels, -0.25)
            else
                drawRow(gfx, args.Self, currentRow, 0, 0, width, 100, 1, nil, showLabels, -0.25)
            end
            for _, image in ipairs(images) do
                assert(image.left >= 0 and image.right <= width and image.top >= 0 and image.bottom <= 100)
            end
            return images, labels
        end
        """;

    private static void Render(LuaGlobal env, GameContext context, bool serialized)
    {
        if (!serialized)
        {
            env.CallMember("renderContext", context);
            return;
        }
        // Exercise both full-scene and delta context payloads used by the native
        // in-game host and browser. Recreate Lua tables as after a JSON decode.
        var serialize = typeof(WebDashboardServer).GetMethod("CreateBrowserLuaTelemetryContext",
            BindingFlags.NonPublic | BindingFlags.Static)!;
        foreach (var fullScene in new[] { true, false })
        {
            var payload = serialize.Invoke(null, [new GameData(), context, fullScene]);
            using var json = JsonDocument.Parse(JsonSerializer.Serialize(payload));
            env.CallMember("renderContext", ToLua(json.RootElement));
        }
    }

    private static object? ToLua(JsonElement value)
    {
        if (value.ValueKind == JsonValueKind.Object)
        {
            var table = new LuaTable();
            foreach (var member in value.EnumerateObject()) table[member.Name] = ToLua(member.Value);
            return table;
        }
        if (value.ValueKind == JsonValueKind.Array)
        {
            var table = new LuaTable();
            table["Count"] = value.GetArrayLength();
            var index = 0;
            foreach (var item in value.EnumerateArray()) table[index++] = ToLua(item);
            return table;
        }
        return value.ValueKind switch
        {
            JsonValueKind.String => value.GetString(),
            JsonValueKind.Number => value.GetDouble(),
            JsonValueKind.True => true,
            JsonValueKind.False => false,
            _ => null
        };
    }

    private static PacenotePlaybackSnapshot Call(string token, int milliseconds) => new(
        100, [new(token, Array.Empty<string>())],
        new DateTimeOffset(2026, 10, 17, 12, 0, 0, TimeSpan.Zero).AddMilliseconds(milliseconds),
        "script", "rbr", "");

    private static LuaGlobal Load(Lua lua, string extra = "")
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        string script;
        do
        {
            script = Path.Combine(directory!.FullName, "src/ZTMZ.PacenoteTool.WebDashboard/dashboards/pacenote_roadbook/script.lua");
            directory = directory.Parent;
        } while (!File.Exists(script) && directory != null);
        var env = lua.CreateEnvironment();
        env.DoChunk(File.ReadAllText(script) + "\n" + """
            local args = { Self = { AnimationTimeSeconds = 10,
                ResolvePacenoteIconToken = function(t) return t end,
                ResolvePacenoteDisplayName = function(t) return t end } }
            function renderContext(context)
                args.GameContext = context
                updateCurrentRow(args, 3)
            end
            function displayedTokens()
                local tokens = {}
                local function rowTokens(row)
                    local items = {}
                    for _, item in ipairs(row.items) do table.insert(items, item.token) end
                    return table.concat(items, ',')
                end
                for i = #history, 1, -1 do table.insert(tokens, rowTokens(history[i])) end
                if currentRow ~= nil then table.insert(tokens, rowTokens(currentRow)) end
                return table.concat(tokens, '|')
            end
            """ + "\n" + extra, "roadbook-dispatch.lua");
        return env;
    }
}
