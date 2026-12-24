namespace ZTMZ.PacenoteTool.Base;

public sealed record AudioOutputDeviceInfo(string Id, string Name, bool IsDefault)
{
    // An HDMI receiver can renegotiate its format without changing its endpoint ID.
    public string DeviceFormat { get; init; } = string.Empty;

    public override string ToString() => Name;
}
