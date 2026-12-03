namespace ZTMZ.PacenoteTool.AC;

// Private telemetry offsets belong to an executable, independently of FMOD compatibility.
internal sealed record ACRMemoryLayout(
    ulong WorldRva, ulong NamePoolRva, ulong SimulationVtable, ulong DamageVtable,
    ulong RallyManagerVtable, ulong RaceStateVtable, ulong Controls, ulong ShiftThresholds,
    ulong EngineHolder, ulong WheelsHolder)
{
    internal static readonly ACRMemoryLayout September = new(
        WorldRva: 0xb4ef3d8, NamePoolRva: 0xb27ba80, SimulationVtable: 0x96fb538,
        DamageVtable: 0x9c11ca8, RallyManagerVtable: 0x9dd8c98, RaceStateVtable: 0x9dd5da0,
        Controls: 0x131c, ShiftThresholds: 0x2f0, EngineHolder: 0x28c0, WheelsHolder: 0x15e8);

    internal static readonly ACRMemoryLayout Build26756580 = new(
        WorldRva: 0xb5b29d8, NamePoolRva: 0xb33ed80, SimulationVtable: 0x977b400,
        DamageVtable: 0x9ca9658, RallyManagerVtable: 0x9e86688, RaceStateVtable: 0x9e7e340,
        Controls: 0x130c, ShiftThresholds: 0x2d0, EngineHolder: 0x2950, WheelsHolder: 0x15d8);

    internal static ACRMemoryLayout? ForExecutable(string sha256) => sha256 switch
    {
        "42C359B0CD24774A86441710FDC7D7DB3BC06B57B3FF30CB9EA5D56FB71448FB" => September,
        "184CAD45FB68C01B80C776BF8C17065705367DFE447F562F57151FAEEBF3112D" => Build26756580,
        _ => null
    };
}
