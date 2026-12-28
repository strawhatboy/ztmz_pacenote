using ZTMZ.PacenoteTool.Base;
using ZTMZ.PacenoteTool.Core;

namespace ZTMZ.PacenoteTool.WpfGUI.Models;


public class UpdateFile : ApplicationUpdateDefinition
{
    public static UpdateFile FromDefinition(ApplicationUpdateDefinition definition)
    {
        return new UpdateFile
        {
            version = definition.version,
            url = definition.url,
            urlRedirected = definition.urlRedirected,
            changelog = definition.changelog,
            changelogs = definition.changelogs,
            minVersionSupported = definition.minVersionSupported
        };
    }
}

public partial class CodriverPackageUpdateFile: ObservableObject {
    public CodriverPackageUpdateFile() {}
    public static CodriverPackageUpdateFile FromStatus(CoDriverPackageUpdateStatus status) {
        var definition = status.Definition;
        return new CodriverPackageUpdateFile {
            Id = definition.id,
            Name = definition.name,
            Description = definition.description,
            Gender = definition.gender,
            Language = definition.language,
            Homepage = definition.homepage,
            Version = definition.version,
            Url = definition.url,
            UrlRedirected = definition.urlRedirected,
            Changelog = definition.changelog,
            NeedUpdate = status.NeedsUpdate,
            NeedDownload = status.NeedsDownload,
            IsAvailable = !status.NeedsDownload,
            OriginalVersion = status.OriginalVersion,
            Path = status.ExistingPackagePath,
            Integrity_simple = definition.integrity_simple,
            Integrity_normal = definition.integrity_normal,
            Integrity_complex = definition.integrity_complex
        };
    }

    public CodriverPackageUpdateFile(CoDriverPackageInfo info) {
        this.Id = info.id;
        this.Name = info.name;
        this.Description = info.description;
        this.Gender = info.gender;
        this.Language = info.language;
        this.Homepage = info.homepage;
        this.Version = info.version;
        this.OriginalVersion = info.version;
        this.Path = info.Path;
        this.Integrity_simple = info.integrity_simple;
        this.Integrity_normal = info.integrity_normal;
        this.Integrity_complex = info.integrity_complex;
    }
    [ObservableProperty]
    public string id;  // uuid
    [ObservableProperty]
    public string name;
    [ObservableProperty]
    public string description;
    [ObservableProperty]
    public string gender;
    [ObservableProperty]
    public string language;
    [ObservableProperty]
    public string homepage;
    [ObservableProperty]
    public string version;
    [ObservableProperty]
    public string originalVersion;

    [ObservableProperty]
    public string url;

    [ObservableProperty]
    public bool urlRedirected;
    [ObservableProperty]
    public string changelog;
    [ObservableProperty]
    public bool needUpdate;
    [ObservableProperty]
    public bool isDownloading;
    [ObservableProperty]
    public bool isInstalling = false;
    [ObservableProperty]
    public bool isExporting = false;
    [ObservableProperty]
    public bool isAvailable = false;
    [ObservableProperty]
    public float downloadProgress = 0;
    [ObservableProperty]
    public bool needDownload = false;    // no local file

    [ObservableProperty]
    public string path;

    [ObservableProperty, NotifyPropertyChangedFor(nameof(Coverage))]
    public float integrity_simple = 0;
    [ObservableProperty, NotifyPropertyChangedFor(nameof(Coverage))]
    public float integrity_normal = 0;
    [ObservableProperty, NotifyPropertyChangedFor(nameof(Coverage))]
    public float integrity_complex = 0;

    public VoiceCoverage Coverage => new(Integrity_simple, Integrity_normal, Integrity_complex);

    public string GenderStr
    {
        get
        {
            switch (gender)
            {
                case "M":
                {
                    return I18NLoader.Instance["misc.gender_male"];
                }
                case "F":
                {
                    return I18NLoader.Instance["misc.gender_female"];
                }
            }

            return I18NLoader.Instance["misc.gender_unknown"];
        }
    }

    public string DisplayText =>
        string.Format("[{0}][{1}] {2}", Language, GenderStr, Name);
}
