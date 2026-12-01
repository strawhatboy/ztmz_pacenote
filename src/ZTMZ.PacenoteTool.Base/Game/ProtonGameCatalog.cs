#nullable enable
using System.Collections.Generic;
using System.Linq;

namespace ZTMZ.PacenoteTool.Base.Game;

/// <summary>Game identities and verified Proton overlay support, shared by providers and helpers.</summary>
public static class ProtonGameCatalog
{
    public const uint EaWrcSteamId = 1849250;
    public const uint DirtRallySteamId = 310560;
    public static readonly ProtonGameIdentity DirtRally = new("dr1", "drt", DirtRallySteamId);
    public const uint DirtRally2SteamId = 690790;
    public static readonly ProtonGameIdentity DirtRally2 = new("dr2", "dirtrally2", DirtRally2SteamId) { SupportsInGameOverlay = true };
    public static readonly ProtonGameIdentity Wrc7 = new("wrc7", "WRC7", 621830) { SupportsInGameOverlay = true };
    public static readonly ProtonGameIdentity Wrc9 = new("wrc9", "WRC9", 1267540) { SupportsInGameOverlay = true };
    public static readonly ProtonGameIdentity WrcGenerations = new("wrcg", "WRCG", 1953520) { SupportsInGameOverlay = true };
    public static readonly ProtonGameIdentity Acr = new("acr", "acr", 3917090) { SupportsInGameOverlay = true };
    public static readonly ProtonGameIdentity EaWrc = new("eawrc", "WRC", EaWrcSteamId);
    public static IReadOnlyList<ProtonGameIdentity> All { get; } = System.Array.AsReadOnly(
        new[] { DirtRally, DirtRally2, Wrc7, Wrc9, WrcGenerations, Acr, EaWrc });
    public static ProtonGameIdentity? Find(uint steamId) => All.SingleOrDefault(game => game.SteamId == steamId);
    public static ProtonGameIdentity? Find(string id) => All.SingleOrDefault(game => game.Id == id);
}
