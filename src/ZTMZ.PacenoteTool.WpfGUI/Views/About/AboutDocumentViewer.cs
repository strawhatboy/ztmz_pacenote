using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
using System.Windows.Navigation;

namespace ZTMZ.PacenoteTool.WpfGUI.Views.About;

public sealed class AboutDocumentViewer : FlowDocumentScrollViewer
{
    public AboutDocumentViewer()
    {
        MaxWidth = 660;
        MaxHeight = 480;
        IsToolBarVisible = false;
        Background = Brushes.Transparent;
        BorderThickness = new Thickness(0);
        SetResourceReference(FontFamilyProperty, "AppFontFamily");
        SetResourceReference(ForegroundProperty, "TextFillColorPrimaryBrush");
        var paragraph = new Style(typeof(Paragraph));
        paragraph.Setters.Add(new Setter(Block.MarginProperty, new Thickness(0, 2, 0, 2)));
        Resources.Add(typeof(Paragraph), paragraph);
        var heading = new Style(typeof(Paragraph), paragraph);
        heading.Setters.Add(new Setter(Block.TextAlignmentProperty, TextAlignment.Center));
        heading.Setters.Add(new Setter(TextElement.FontWeightProperty, FontWeights.SemiBold));
        heading.Setters.Add(new Setter(TextElement.FontSizeProperty, new DynamicResourceExtension("AppSubtitleFontSize")));
        heading.Setters.Add(new Setter(Block.MarginProperty, new Thickness(0, 12, 0, 4)));
        Resources.Add("AboutHeading", heading);
        AddHandler(Hyperlink.RequestNavigateEvent, new RequestNavigateEventHandler(OpenLink));
    }

    public AboutDocumentViewer(string text) : this()
    {
        Document = new FlowDocument(new Paragraph(new Run(text))) { PagePadding = new Thickness(4) };
    }

    protected override void OnPropertyChanged(DependencyPropertyChangedEventArgs e)
    {
        base.OnPropertyChanged(e);
        if (e.Property == DocumentProperty && e.NewValue is FlowDocument document)
        {
            document.SetResourceReference(TextElement.FontFamilyProperty, "AppFontFamily");
            document.SetResourceReference(TextElement.FontSizeProperty, "AppBodyStrongFontSize");
            document.SetResourceReference(TextElement.ForegroundProperty, "TextFillColorPrimaryBrush");
        }
    }

    private static void OpenLink(object sender, RequestNavigateEventArgs args)
    {
        if (args.Uri.Scheme is "https" or "http")
        {
            args.Handled = true;
            try
            {
                Process.Start(new ProcessStartInfo(args.Uri.AbsoluteUri) { UseShellExecute = true });
            }
            catch (System.ComponentModel.Win32Exception exception)
            {
                NLog.LogManager.GetCurrentClassLogger().Warn(exception, "Unable to open {0}", args.Uri);
            }
        }
    }
}
