using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
using PoE2CampaignOverlay.Models;
using Brush = System.Windows.Media.Brush;
using Button = System.Windows.Controls.Button;
using Color = System.Windows.Media.Color;

namespace PoE2CampaignOverlay.Services;

public class LineRenderer
{
    private static readonly Brush MainTextBrush = Freeze(Color.FromRgb(0xEC, 0xE7, 0xDD));
    private static readonly Brush OptionalTextBrush = Freeze(Color.FromRgb(0xBF, 0xB8, 0xAB));
    private static readonly Brush NumberBrush = Freeze(Color.FromRgb(0xD8, 0xB2, 0x6E));
    private static readonly Brush RewardBrush = Freeze(Color.FromRgb(0x76, 0xE8, 0x9C));
    private static readonly Brush TipBgBrush = Freeze(Color.FromArgb(0x45, 0x5C, 0x1A, 0x24));
    private static readonly Brush TipBorderBrush = Freeze(Color.FromArgb(0x80, 0xA8, 0x43, 0x52));
    private static readonly Brush TipLabelBrush = Freeze(Color.FromRgb(0xFA, 0x9B, 0xA7));
    private static readonly Brush TipTextBrush = Freeze(Color.FromRgb(0xE8, 0xD0, 0xD3));
    private static readonly Brush ActiveSubZoneBg = Freeze(Color.FromArgb(0x38, 0xC8, 0x9B, 0x3C));
    private static readonly Brush ActiveSubZoneBorder = Freeze(Color.FromRgb(0xD6, 0xAF, 0x66));

    public UIElement RenderStep(
        GuideStepItem step,
        int stepNumber,
        string stepMapName,
        double fontSize,
        bool showBossTips,
        bool isActiveSubZone,
        Action<GuideStepItem>? onComplete = null)
    {
        var outer = new DockPanel
        {
            LastChildFill = true
        };

        // Clickable numbered checkmark button (e.g. "1." -> hover shows ✓)
        if (onComplete != null)
        {
            var doneBtn = new Button
            {
                Content = $"{stepNumber}.",
                MinWidth = 24,
                Height = 22,
                Margin = new Thickness(0, 1, 8, 0),
                Padding = new Thickness(3, 0, 3, 0),
                FontSize = Math.Max(11, fontSize - 2),
                FontWeight = FontWeights.Bold,
                Foreground = NumberBrush,
                Background = Freeze(Color.FromArgb(0x66, 0x1D, 0x19, 0x15)),
                BorderBrush = Freeze(Color.FromArgb(0x99, 0x6B, 0x56, 0x36)),
                BorderThickness = new Thickness(1),
                VerticalAlignment = VerticalAlignment.Top,
                Cursor = System.Windows.Input.Cursors.Hand,
                ToolTip = "Kattints a pipáláshoz / eltüntetéshez"
            };
            doneBtn.MouseEnter += (_, _) =>
            {
                doneBtn.Content = "✓";
                doneBtn.Foreground = RewardBrush;
            };
            doneBtn.MouseLeave += (_, _) =>
            {
                doneBtn.Content = $"{stepNumber}.";
                doneBtn.Foreground = NumberBrush;
            };
            doneBtn.Click += (_, _) => onComplete(step);
            DockPanel.SetDock(doneBtn, Dock.Left);
            outer.Children.Add(doneBtn);
        }

        var container = new StackPanel();
        outer.Children.Add(container);

        // Main row: [BADGE] Step description [ITT VAGY] [OPTIONAL]
        var tb = new TextBlock
        {
            TextWrapping = TextWrapping.Wrap,
            FontSize = fontSize,
            Foreground = step.Optional ? OptionalTextBrush : MainTextBrush,
            LineHeight = fontSize * 1.4
        };

        var (bg, border, fg) = GetBadgeColors(step.Badge);
        var badgePill = new Border
        {
            Background = bg,
            BorderBrush = border,
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(3),
            Padding = new Thickness(5, 1, 5, 1),
            Margin = new Thickness(0, 0, 7, -1),
            VerticalAlignment = VerticalAlignment.Center,
            Child = new TextBlock
            {
                Text = step.Badge.ToUpperInvariant(),
                Foreground = fg,
                FontSize = Math.Max(9.5, fontSize - 3.5),
                FontWeight = FontWeights.Bold
            }
        };
        tb.Inlines.Add(new InlineUIContainer(badgePill) { BaselineAlignment = BaselineAlignment.Center });

        // Always show which map this quest step belongs to
        if (!string.IsNullOrWhiteSpace(stepMapName))
        {
            var mapPill = new Border
            {
                Background = Freeze(Color.FromRgb(0x23, 0x1D, 0x13)),
                BorderBrush = Freeze(Color.FromRgb(0x8F, 0x73, 0x47)),
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(3),
                Padding = new Thickness(5, 1, 5, 1),
                Margin = new Thickness(0, 0, 7, -1),
                VerticalAlignment = VerticalAlignment.Center,
                Child = new TextBlock
                {
                    Text = $"📍 {stepMapName}",
                    Foreground = Freeze(Color.FromRgb(0xFE, 0xC8, 0x7A)),
                    FontSize = Math.Max(9.5, fontSize - 3.5),
                    FontWeight = FontWeights.SemiBold
                }
            };
            tb.Inlines.Add(new InlineUIContainer(mapPill) { BaselineAlignment = BaselineAlignment.Center });
        }

        tb.Inlines.Add(new Run(step.Text));

        if (isActiveSubZone)
        {
            var herePill = new Border
            {
                Background = Freeze(Color.FromRgb(0x3D, 0x2E, 0x10)),
                BorderBrush = ActiveSubZoneBorder,
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(3),
                Padding = new Thickness(4, 0, 4, 0),
                Margin = new Thickness(6, 0, 0, -1),
                Child = new TextBlock
                {
                    Text = "AKTÍV ZÓNA",
                    Foreground = Freeze(Color.FromRgb(0xFF, 0xE2, 0x99)),
                    FontSize = Math.Max(9, fontSize - 4),
                    FontWeight = FontWeights.Bold
                }
            };
            tb.Inlines.Add(new InlineUIContainer(herePill) { BaselineAlignment = BaselineAlignment.Center });
        }

        if (step.Optional)
        {
            var optPill = new Border
            {
                Background = Freeze(Color.FromArgb(0x66, 0x2E, 0x28, 0x3A)),
                BorderBrush = Freeze(Color.FromArgb(0x99, 0x7A, 0x6B, 0x99)),
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(3),
                Padding = new Thickness(4, 0, 4, 0),
                Margin = new Thickness(6, 0, 0, -1),
                Child = new TextBlock
                {
                    Text = "OPCIONÁLIS",
                    Foreground = Freeze(Color.FromRgb(0xC9, 0xB8, 0xEB)),
                    FontSize = Math.Max(9, fontSize - 4),
                    FontWeight = FontWeights.SemiBold
                }
            };
            tb.Inlines.Add(new InlineUIContainer(optPill) { BaselineAlignment = BaselineAlignment.Center });
        }

        container.Children.Add(tb);

        if (!string.IsNullOrWhiteSpace(step.Reward))
        {
            container.Children.Add(new TextBlock
            {
                Text = $"✦ Reward: {step.Reward}",
                Foreground = RewardBrush,
                FontSize = Math.Max(11, fontSize - 1.5),
                FontWeight = FontWeights.SemiBold,
                TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(6, 3, 0, 0)
            });
        }

        if (showBossTips && !string.IsNullOrWhiteSpace(step.Tip))
        {
            string label = "Tip:";
            string body = step.Tip;
            int colon = step.Tip.IndexOf(':');
            if (colon > 0 && colon < 15)
            {
                label = step.Tip[..(colon + 1)];
                body = step.Tip[(colon + 1)..].TrimStart();
            }

            var tipTb = new TextBlock
            {
                TextWrapping = TextWrapping.Wrap,
                FontSize = Math.Max(11, fontSize - 2),
                LineHeight = Math.Max(11, fontSize - 2) * 1.35
            };
            tipTb.Inlines.Add(new Run(label + " ") { Foreground = TipLabelBrush, FontWeight = FontWeights.SemiBold });
            tipTb.Inlines.Add(new Run(body) { Foreground = TipTextBrush });

            container.Children.Add(new Border
            {
                Background = TipBgBrush,
                BorderBrush = TipBorderBrush,
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(4),
                Padding = new Thickness(8, 4, 8, 4),
                Margin = new Thickness(6, 4, 0, 0),
                Child = tipTb
            });
        }

        if (isActiveSubZone)
        {
            return new Border
            {
                Background = ActiveSubZoneBg,
                BorderBrush = ActiveSubZoneBorder,
                BorderThickness = new Thickness(2, 0, 0, 0),
                CornerRadius = new CornerRadius(3),
                Padding = new Thickness(6, 4, 6, 4),
                Margin = new Thickness(0, 3, 0, 5),
                Child = outer
            };
        }

        outer.Margin = new Thickness(0, 3, 0, 5);
        return outer;
    }

    public UIElement RenderNextZonePreview(GuidePage nextPage, double fontSize)
    {
        string firstStepSummary = nextPage.Steps.Count > 0 ? nextPage.Steps[0].Text : string.Empty;
        if (firstStepSummary.Length > 72)
            firstStepSummary = firstStepSummary[..70].TrimEnd() + "…";

        var tb = new TextBlock
        {
            FontSize = Math.Max(11, fontSize - 2),
            TextTrimming = TextTrimming.CharacterEllipsis
        };
        tb.Inlines.Add(new Run($"Következő ({nextPage.Act}.{nextPage.PageInAct}) ") { Foreground = Freeze(Color.FromRgb(0x9E, 0x84, 0x58)), FontWeight = FontWeights.SemiBold });
        tb.Inlines.Add(new Run(nextPage.ZoneName) { Foreground = Freeze(Color.FromRgb(0xD8, 0xC4, 0x9C)), FontWeight = FontWeights.SemiBold });
        if (!string.IsNullOrEmpty(firstStepSummary))
            tb.Inlines.Add(new Run($" — {firstStepSummary}") { Foreground = Freeze(Color.FromRgb(0x8D, 0x87, 0x7D)) });

        return new Border
        {
            Background = Freeze(Color.FromArgb(0x44, 0x1A, 0x17, 0x20)),
            BorderBrush = Freeze(Color.FromArgb(0x55, 0x6B, 0x56, 0x36)),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(3),
            Padding = new Thickness(8, 4, 8, 4),
            Margin = new Thickness(0, 5, 0, 2),
            Child = tb
        };
    }

    private static (Brush bg, Brush border, Brush fg) GetBadgeColors(string badge)
    {
        string b = badge.ToLowerInvariant();
        if (b.Contains("kill") || b.Contains("boss"))
            return (Freeze(Color.FromRgb(0x42, 0x13, 0x1A)), Freeze(Color.FromRgb(0x9E, 0x33, 0x42)), Freeze(Color.FromRgb(0xFF, 0x9E, 0xA8)));
        if (b.Contains("waypoint"))
            return (Freeze(Color.FromRgb(0x12, 0x2B, 0x40)), Freeze(Color.FromRgb(0x2E, 0x73, 0xA8)), Freeze(Color.FromRgb(0x7D, 0xD3, 0xFC)));
        if (b.Contains("pick"))
            return (Freeze(Color.FromRgb(0x11, 0x33, 0x22)), Freeze(Color.FromRgb(0x2D, 0x8A, 0x5B)), Freeze(Color.FromRgb(0x86, 0xEF, 0xAC)));
        if (b.Contains("trial") || b.Contains("conqueror"))
            return (Freeze(Color.FromRgb(0x2B, 0x16, 0x42)), Freeze(Color.FromRgb(0x7B, 0x46, 0xB5)), Freeze(Color.FromRgb(0xD8, 0xB4, 0xFE)));
        if (b.Contains("travel"))
            return (Freeze(Color.FromRgb(0x2D, 0x23, 0x12)), Freeze(Color.FromRgb(0x8F, 0x73, 0x47)), Freeze(Color.FromRgb(0xFE, 0xC0, 0x76)));
        if (b.Contains("vendor"))
            return (Freeze(Color.FromRgb(0x13, 0x30, 0x30)), Freeze(Color.FromRgb(0x2F, 0x85, 0x85)), Freeze(Color.FromRgb(0x81, 0xE6, 0xD9)));

        return (Freeze(Color.FromRgb(0x3B, 0x26, 0x0E)), Freeze(Color.FromRgb(0xA6, 0x72, 0x29)), Freeze(Color.FromRgb(0xFD, 0xD2, 0x79)));
    }

    private static Brush Freeze(Color c)
    {
        var b = new SolidColorBrush(c);
        b.Freeze();
        return b;
    }
}
