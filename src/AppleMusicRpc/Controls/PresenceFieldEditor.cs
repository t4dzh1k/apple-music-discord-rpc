using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using ComboBox = System.Windows.Controls.ComboBox;
using TextBox = System.Windows.Controls.TextBox;

namespace AppleMusicRpc.Controls;

public sealed class PresenceFieldEditor : StackPanel
{
    private sealed record Choice(string Name, string? Template)
    {
        public override string ToString() => Name;
    }
    private readonly TextBlock label = new() { Margin = new Thickness(0, 0, 0, 7), FontSize = 14 };
    private readonly ComboBox choices = new() { DisplayMemberPath = "Name", Margin = new Thickness(0, 0, 0, 6) };
    private readonly TextBox custom = new() { MaxLength = 512, Tag = "Example: {artist} — {title}", FontSize = 14 };
    private bool loading;
    private static readonly Choice[] Options =
    [
        new("Apple Music", "Apple Music"),
        new("Track title", "{title}"), new("Artist", "{artist}"), new("Album title", "{album}"),
        new("Artist — track title", "{artist} — {title}"), new("Release date", "{release_date}"),
        new("Release year", "{release_year}"), new("Genre", "{genre}"), new("Duration", "{duration}"),
        new("Playback position", "{position}"), new("Time remaining", "{remaining}"),
        new("Playback status", "{status}"), new("Track number", "{track_number}"),
        new("Hidden / no text", ""), new("Custom text / template", null)
    ];

    public string Label { get => label.Text; set { label.Text = value; choices.SetValue(AutomationProperties.NameProperty, value); } }
    public string TemplateValue => choices.SelectedItem is Choice choice ? choice.Template ?? custom.Text : "";
    public bool AllowHide { set => choices.ItemsSource = value ? Options : Options.Where(o => o.Template != "").ToArray(); }
    public event EventHandler? ValueChanged;

    public PresenceFieldEditor()
    {
        Margin = new Thickness(0, 0, 0, 14);
        Children.Add(label);
        Children.Add(choices);
        Children.Add(custom);
        custom.SetValue(AutomationProperties.NameProperty, "Custom text or template");
        custom.ToolTip = "Placeholders: {title}, {artist}, {album}, {release_date}, {release_year}, {genre}, {duration}, {position}, {remaining}, {status}, {track_number}";
        choices.ItemsSource = Options;
        choices.SelectionChanged += (_, _) =>
        {
            custom.Visibility = choices.SelectedItem is Choice { Template: null } ? Visibility.Visible : Visibility.Collapsed;
            if (!loading) ValueChanged?.Invoke(this, EventArgs.Empty);
        };
        custom.TextChanged += (_, _) => { if (!loading) ValueChanged?.Invoke(this, EventArgs.Empty); };
        SetTemplate("{title}");
    }

    public void SetTemplate(string? value)
    {
        loading = true;
        custom.Text = value ?? "";
        choices.SelectedItem = Options.FirstOrDefault(o => o.Template == (value ?? "")) ?? Options[^1];
        loading = false;
    }
}
