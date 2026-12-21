using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Documents;
using Keldoryx.ShellMenu.Core.Localization;

namespace Keldoryx.ShellMenu.App.Infrastructure;

/// <summary>
/// XAML'deki sabit Türkçe metinleri (TextBlock, Run, içerik, başlık, ipucu, sütun başlığı) seçili dile çevirir.
/// Bağlamalı (binding) değerlere dokunmaz; onlar kodda <see cref="Loc.T"/> ile çevrilir.
/// </summary>
public static class UiLocalizer
{
    public static void Apply(DependencyObject root)
    {
        if (!Loc.IsEnglish) return;
        Walk(root);
    }

    private static void Walk(object node)
    {
        if (node is not DependencyObject d) return;

        if (node is FrameworkElement fe && fe.ToolTip is string tip && !Bound(fe, FrameworkElement.ToolTipProperty))
            fe.ToolTip = Loc.T(tip);
        if (node is FrameworkContentElement fce && fce.ToolTip is string tip2)
            fce.ToolTip = Loc.T(tip2);

        switch (node)
        {
            case Window w:
                w.Title = Loc.T(w.Title);
                break;
            case TextBlock tb:
                if (Bound(tb, TextBlock.TextProperty)) return;
                if (tb.Inlines.Count <= 1 && tb.Inlines.FirstInline is null or Run)
                {
                    if (tb.Inlines.FirstInline is Run r && Bound(r, Run.TextProperty)) return;
                    tb.Text = Loc.T(tb.Text);
                    return;
                }
                break;
            case Run run:
                if (!Bound(run, Run.TextProperty)) run.Text = Loc.T(run.Text);
                return;
            case HeaderedContentControl h when h.Header is string hs:
                h.Header = Loc.T(hs);
                break;
            case HeaderedItemsControl hi when hi.Header is string his:
                hi.Header = Loc.T(his);
                break;
        }

        if (node is ContentControl cc && cc.Content is string s && !Bound(cc, ContentControl.ContentProperty))
            cc.Content = Loc.T(s);

        if (node is ListView { View: GridView gv })
            foreach (var col in gv.Columns)
                if (col.Header is string ch) col.Header = Loc.T(ch);

        foreach (object child in LogicalTreeHelper.GetChildren(d).Cast<object>().ToList())
            Walk(child);
    }

    private static bool Bound(DependencyObject d, DependencyProperty p) => BindingOperations.IsDataBound(d, p);
}
