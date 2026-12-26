using System.Collections.Generic;
using System.IO;

namespace ZTMZ.PacenoteTool.Base.Game
{
    public class BasePacenoteReader : IGamePacenoteReader
    {
        private readonly IApplicationPaths _paths;
        private IApplicationPaths Paths => _paths ?? AppLevelVariables.Instance;

        public BasePacenoteReader() { }
        public BasePacenoteReader(IApplicationPaths paths) => _paths = paths;

        public virtual ScriptReader ReadPacenoteRecord(string profile, IGame game, string track)
        {
            var scriptFile = GetScriptFileForReplaying(profile, game, track);
            if (string.IsNullOrWhiteSpace(scriptFile) || !File.Exists(scriptFile))
            {
                return new ScriptReader();
            }

            return ScriptReader.ReadFromFile(scriptFile);
        }

        public virtual string GetScriptFileForReplaying(string profile, IGame game, string track, bool fallbackToDefault = true)
        {
            if (fallbackToDefault)
            {
                var script = new PacenoteProfiles(Paths).FindStage(profile, game.Name, track);
                // Retain virtual dispatch for game-specific bundled aliases and native fallbacks.
                return script ?? GetScriptFileForReplaying(Constants.DEFAULT_PROFILE, game, track, false);
            }

            var filePath = Paths.GetPath(
                Path.Combine(Constants.PATH_PROFILES, profile, game.Name, $"{track}.pacenote"));
            return File.Exists(filePath) ? filePath : string.Empty;
        }

        // If not exist, ask user to create one or readonly open the replay script.
        public virtual string GetScriptFileForRecording(string profile, IGame game, string track)
        {
            string filePath = Paths.GetPath(
                Path.Combine(Constants.PATH_PROFILES, profile, game.Name, $"{track}.pacenote"));
            return filePath;
        }
    }
}
