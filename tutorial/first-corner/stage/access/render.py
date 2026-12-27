"""Run python render.py with the WPF app already built in Debug.

Use the production dialog layout without calling ShowDialogAsync, probing a game
or executing the command to restart the app.
"""

from pathlib import Path
import subprocess as sp

here = Path(__file__).resolve().parent
app = here.parents[3] / "src/ZTMZ.PacenoteTool.WpfGUI"


def extract(file, start, end):
    text = (app / file).read_text(encoding="utf-8-sig")
    a = text.index(start)
    b = text.index(end, a)
    return text[a:b].rstrip()


dialog = extract("Services/GameAccessDialog.cs", "var canRestart =", ".ShowDialogAsync();")
dialog = dialog.replace("var choice = await new Dialog", "return new Dialog")
source = f"""
using System.Windows;
using System.Windows.Controls;
using ZTMZ.PacenoteTool.Base.Game;
using ZTMZ.PacenoteTool.Core;
using Dialog = Wpf.Ui.Controls.MessageBox;

partial class Program
{{
    static string Text(string key) => Shell.T(key);
    static TextBlock Paragraph(string text) => new() {{ Text = text, TextWrapping = TextWrapping.Wrap }};
    static Dialog CreateDialog(GameSetupPrompt prompt)
    {{
        {dialog};
    }}
}}
"""
(here / "obj").mkdir(exist_ok=True)
(here / "obj/Presentation.g.cs").write_text(source, encoding="utf-8")
sp.run(["dotnet", "run", "--project", "AccessSample.csproj"], cwd=here, check=True)
