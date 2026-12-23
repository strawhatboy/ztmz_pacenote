using ZTMZ.PacenoteTool.Base.Script;

namespace ZTMZ.PacenoteTool.AC;

// Both the live bridge and offline DataTable converter use this mapping.
internal static class ACRPacenoteTokenMap
{
    private static readonly IReadOnlyDictionary<string, string> TokenMap =
        new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["Left1"] = "1_left", ["Left2"] = "2_left", ["Left3"] = "3_left", ["Left4"] = "4_left", ["Left5"] = "5_left", ["Left6"] = "6_left",
            ["Right1"] = "1_right", ["Right2"] = "2_right", ["Right3"] = "3_right", ["Right4"] = "4_right", ["Right5"] = "5_right", ["Right6"] = "6_right",
            ["LeftHP"] = "hairpin_left", ["RightHP"] = "hairpin_right", ["Flat"] = "flat", ["FlatLeft"] = "flat_left", ["FlatRight"] = "flat_right",
            ["Into"] = "into", ["And"] = "and", ["Long"] = "long", ["VeryLong"] = "verylong", ["Short"] = "short", ["Crest"] = "crest", ["OverCrest"] = "over_crest",
            ["OverBumps"] = "over_bumps", ["Dip"] = "dip", ["Opens"] = "opens", ["OpensLate"] = "opens,late", ["OpensToFlat"] = "opens_to_flat",
            ["Tightens"] = "tightens", ["TightensLate"] = "tightens,late", ["Tighten1"] = "tightens_to_1", ["Tighten2"] = "tightens_to_2", ["Tighten3"] = "tightens_to_3", ["Tighten4"] = "tightens_to_4", ["Tighten5"] = "tightens_to_5", ["Tighten6"] = "tightens_to_6",
            ["DontCut"] = "dont_cut", ["Caution"] = "caution", ["SlowDown"] = "slow", ["Sudden"] = "sudden", ["Narrows"] = "narrows", ["KeepLeft"] = "keep_left", ["KeepIn"] = "keep_in", ["KeepOut"] = "keep_out",
            ["Finish"] = "finish", ["Inside"] = "inside", ["Late"] = "late", ["AfterEnd"] = "after", ["AfterFinish"] = "after,finish", ["AfterJunction"] = "after,junction", ["AtJunction"] = "at_junction", ["AtTheJunction"] = "at_junction",
            ["BadCamber"] = "bad_camber", ["BigCut"] = "big_cut", ["Blind"] = "unseen", ["Brake"] = "brake", ["Bumps"] = "bumps", ["Cut"] = "cut", ["DitchInside"] = "ditches_inside", ["DitchOutside"] = "ditches_outside",
            // Direction instructions at junctions; ZTMZ's "go" means the race-start cue.
            ["GoLeft"] = "left", ["GoRight"] = "right", ["GoStraight"] = "go_straight", ["HeavyBrake"] = "hard,brake", ["IntoDip"] = "into,dip", ["JumpMaybe"] = "jump_maybe", ["Junction"] = "junction",
            ["KeepMiddle"] = "keep_middle", ["KeepRight"] = "keep_right", ["Kinks"] = "kinks", ["KinksStartingLeft"] = "kinks,slight_left", ["KinksStartingRight"] = "kinks,slight_right", ["LeftAcuteHP"] = "left_acute", ["LeftFlat"] = "flat_left", ["LeftKink"] = "slight_left", ["LeftOpenHP"] = "open_hairpin_left", ["LeftSquare"] = "square_left",
            ["LogsInside"] = "logs_inside", ["LogsOutside"] = "logs_outside", ["OnAsphalt"] = "tarmac", ["OnTarmac"] = "tarmac", ["Tarmac"] = "tarmac", ["OnGravel"] = "gravel", ["Over"] = "over", ["OverBridge"] = "over_bridge", ["OverBump"] = "over_bumps", ["OverJumpSmall"] = "over_small_jump", ["OverSmallJump"] = "over_small_jump", ["OverDip"] = "over_dip", ["OverBigCrest"] = "over_big_crest", ["OverSmallCrest"] = "over_small_crest",
            ["RightAcuteHP"] = "right_acute", ["RightChicane"] = "right,chicane", ["RightChicaneEntry"] = "right_entry_chicane", ["RightFlat"] = "flat_right", ["RightKink"] = "slight_right", ["RightOpenHP"] = "open_hairpin_right", ["RightSquare"] = "square_right",
            ["SmallCut"] = "small_cut", ["StopAtMarshals"] = "stop,marshalls", ["ThroughGate"] = "through_gate", ["ThroughTunnel"] = "through_tunnel", ["UpHill"] = "uphill", ["Widens"] = "widens",

            // Synonyms and detail calls verified against the active ZTMZ data.zdb vocabulary.
            ["After"] = "after", ["AfterCrossroad"] = "after,junction", ["AfterTheSign"] = "after,sign", ["AfterTheSigns"] = "after,sign",
            ["AroundBale"] = "around_bales", ["AroundBarrel"] = "around_bales", ["AroundPole"] = "around,post", ["AroundPoles"] = "around,post", ["AroundSign"] = "around_sign", ["AroundSigns"] = "around_sign", ["AroundTyres"] = "around,tyres",
            ["Asphalt"] = "tarmac",
            ["AtTheBale"] = "at,bales", ["AtTheBarrel"] = "at,bales", ["AtTheCrossroad"] = "at,junction", ["AtTheGate"] = "at,gate", ["AtTheHouse"] = "at,house", ["AtThePoles"] = "at,post", ["AtTheRail"] = "at,rails", ["AtTheRoundabout"] = "at,roundabout", ["AtTheSign"] = "at,sign", ["AtTheSigns"] = "at,sign", ["AtTheTyres"] = "at,tyres",
            ["Bale"] = "bales", ["Barrel"] = "bales", ["BigCrest"] = "big_crest", ["BigDip"] = "big,dip", ["Bridge"] = "bridge", ["Bump"] = "bumps",
            ["CautionInside"] = "caution,inside", ["CautionOutside"] = "caution,outside", ["Chicane"] = "chicane", ["Cobbles"] = "cobble", ["Concrete"] = "concrete", ["CrestBig"] = "big_crest", ["CrestOver"] = "over_crest", ["CrestSmall"] = "small_crest", ["Crossroad"] = "junction", ["CutIn"] = "cut,inside",
            ["Ditch"] = "ditches", ["Down"] = "downhill", ["Downhill"] = "downhill", ["Early"] = "early",
            ["FlatCrest"] = "flat,crest", ["FlatOut"] = "flat", ["Ford"] = "ford", ["Gate"] = "gate", ["Gravel"] = "gravel", ["Handbrake"] = "handbrake", ["Hidden"] = "unseen", ["Hole"] = "hole", ["HoleInside"] = "hole,inside", ["HoleOutside"] = "hole,outside", ["Holes"] = "hole", ["Ice"] = "ice", ["Immediate"] = "directly",
            ["Jump"] = "jump", ["JumpBig"] = "big_jump", ["JumpOver"] = "over_jump", ["JumpSmall"] = "small_jump",
            ["Left"] = "left", ["LeftChicane"] = "left,chicane", ["LeftChicaneEntry"] = "left_entry_chicane", ["LeftEasy"] = "left,easy", ["LeftFast"] = "left,fast", ["LeftHard"] = "left,hard", ["LeftRight"] = "left,right", ["LeftSudden"] = "sudden,left", ["LeftVeryHard"] = "left,very,hard",
            ["Logs"] = "logs", ["LongMale"] = "long", ["LongStraight"] = "long,straight", ["Loose"] = "loose_gravel", ["LoseGravel"] = "loose_gravel", ["LooseGravel"] = "loose_gravel",
            ["Minus"] = "minus", ["Mud"] = "slippery", ["NarrowsInside"] = "narrows,inside", ["NarrowsLeft"] = "narrows,left", ["NarrowsOutside"] = "narrows,outside", ["NarrowsRight"] = "narrows,right",
            ["Numb01"] = "1", ["Numb02"] = "2", ["Numb03"] = "3", ["Numb04"] = "4", ["Numb05"] = "5", ["Numb06"] = "6", ["Numb07"] = "7",
            ["OnCobbles"] = "cobble", ["OnConcrete"] = "concrete", ["OnIce"] = "ice", ["OnLooseGravel"] = "loose_gravel", ["OnPavement"] = "tarmac", ["OnSnow"] = "snow", ["OnSnowAndIce"] = "snow,ice",
            ["Outside"] = "outside", ["OverBigJump"] = "over_big_jump", ["OverJump"] = "over_jump", ["Pavement"] = "tarmac", ["Plus"] = "plus", ["Pole"] = "post", ["Poles"] = "post", ["Pothole"] = "hole", ["Pothole1"] = "hole", ["Pothole2"] = "hole", ["Potholes"] = "hole", ["Potholes1"] = "hole", ["Potholes2"] = "hole",
            ["Right"] = "right", ["RightEasy"] = "right,easy", ["RightFast"] = "right,fast", ["RightHard"] = "right,hard", ["RightLeft"] = "right,left", ["RightSudden"] = "sudden,right", ["RightVeryHard"] = "right,very,hard",
            ["Rock"] = "rocks", ["Rocks"] = "rocks", ["RocksInside"] = "rocks_inside", ["RocksOutside"] = "rocks_outside", ["Rough"] = "rough", ["Roundabout"] = "roundabout", ["Ruts"] = "ruts", ["ShortMale"] = "short", ["Sign"] = "sign", ["Signs"] = "sign", ["Slippery"] = "slippery", ["SmallCrest"] = "small_crest", ["Snow"] = "snow", ["SnowAndIce"] = "snow,ice",
            ["SuddenLeft"] = "sudden,left", ["SuddenRight"] = "sudden,right", ["Threes"] = "3", ["ThreesInside"] = "3,inside", ["ThreesOutside"] = "3,outside", ["ThroughWater"] = "through,water_splash",
            ["Tree"] = "tree", ["TreeInside"] = "tree,inside", ["TreeOutside"] = "tree,outside", ["Trees"] = "tree", ["TreesInside"] = "tree,inside", ["TreesOutside"] = "tree,outside", ["Tunnel"] = "tunnel", ["Tyres"] = "tyres", ["UnderBridge"] = "under_bridge", ["Up"] = "uphill", ["VeryLongStraight"] = "verylong,straight", ["Water"] = "water_splash", ["WaterSplash"] = "water_splash", ["Wet"] = "slippery", ["WidensInside"] = "widens,inside", ["WidensLeft"] = "widens,left", ["WidensOutside"] = "widens,outside", ["WidensRight"] = "widens,right"
        };

    internal static bool TryMap(string source, IEnumerable<string> vocabulary, out string[] tokens)
    {
        tokens = [];
        if (string.IsNullOrWhiteSpace(source)) return false;
        var result = new List<string>();
        foreach (var atom in source.Split('-', StringSplitOptions.TrimEntries))
        {
            if (atom.StartsWith("Pause", StringComparison.OrdinalIgnoreCase) ||
                atom.StartsWith("sPause", StringComparison.OrdinalIgnoreCase) ||
                atom.StartsWith("s_ResetPause", StringComparison.OrdinalIgnoreCase)) continue;

            if (TokenMap.TryGetValue(atom, out var mapped))
            {
                result.AddRange(mapped.Split(','));
                continue;
            }

            if (!atom.StartsWith("Dist", StringComparison.OrdinalIgnoreCase) ||
                atom.AsSpan(4).ContainsAnyExceptInRange('0', '9')) return false;
            var distance = PacenoteDistance.Nearest(PacenoteDistance.Metres(atom[4..]), vocabulary);
            if (distance is null) return false;
            result.Add(distance);
        }
        tokens = result.ToArray();
        return true;
    }
}
