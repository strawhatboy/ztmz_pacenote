using System.Windows.Controls;
using ZTMZ.PacenoteTool.Base;

namespace ZTMZ.PacenoteTool.WpfGUI.Views.About;

partial class Sponsors : UserControl
{
    public Sponsors()
    {
        InitializeComponent();
        MajorSponsor.Text = SponsorCatalog.MajorSponsor;
        SponsorNames.Text = string.Join("　", SponsorCatalog.SponsorNames);
    }

}
