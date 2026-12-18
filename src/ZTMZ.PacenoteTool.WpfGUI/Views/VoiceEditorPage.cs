using System.Windows;
using System.Windows.Controls;
using ZTMZ.PacenoteTool.Base;
using ZTMZ.PacenoteTool.WpfGUI.ViewModels;

namespace ZTMZ.PacenoteTool.WpfGUI.Views;

public sealed class VoiceEditorPage : Page
{
    public VoiceEditorPage()
    {
        SetResourceReference(Wpf.Ui.Controls.NavigationView.HeaderContentProperty, "studio.editor");
        SetResourceReference(FontFamilyProperty, "AppFontFamily");
        SetResourceReference(ForegroundProperty, "TextFillColorPrimaryBrush");
    }

    internal void Open(VoiceProject project, VoicePageVM model)
    {
        var editor = new VoiceEditor();
        editor.Start(project, model.Preview, () => App.GetService<INavigationService>().Navigate(typeof(VoicePage)));
        Content = editor;
        editor.Unloaded += async (_, _) =>
        {
            try { await model.ProjectsChangedAsync(); }
            catch (System.Exception error) { await StudioUI.Prompt(editor, error.Message, false); }
        };
    }
}
