using System.Windows.Controls;
using ZTMZ.PacenoteTool.UI.Windows.Game;

namespace ZTMZ.PacenoteTool.WpfGUI.Views;

public sealed record GameModsContext(GameWithImage Game, GameModCatalogPane Catalog);

public partial class GameModsPage : Page
{
    public GameModsPage() => InitializeComponent();
}
