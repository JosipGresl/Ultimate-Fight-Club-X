using System.Windows.Input;

namespace Ultimate_Fight_Club_X;

/// <summary>One line of the "Više" menu: a round icon, a title, an optional explanation and an arrow.</summary>
public partial class MenuRow : ContentView
{
    public static readonly BindableProperty IconProperty =
        BindableProperty.Create(nameof(Icon), typeof(string), typeof(MenuRow), "");

    public static readonly BindableProperty TitleProperty =
        BindableProperty.Create(nameof(Title), typeof(string), typeof(MenuRow), "");

    public static readonly BindableProperty SubtitleProperty =
        BindableProperty.Create(nameof(Subtitle), typeof(string), typeof(MenuRow), "",
            propertyChanged: (bindable, _, _) => ((MenuRow)bindable).OnPropertyChanged(nameof(HasSubtitle)));

    public static readonly BindableProperty CommandProperty =
        BindableProperty.Create(nameof(Command), typeof(ICommand), typeof(MenuRow), null);

    public static readonly BindableProperty IsDangerProperty =
        BindableProperty.Create(nameof(IsDanger), typeof(bool), typeof(MenuRow), false);

    /// <summary>The thin line under the row; the last row of a card switches it off.</summary>
    public static readonly BindableProperty ShowDividerProperty =
        BindableProperty.Create(nameof(ShowDivider), typeof(bool), typeof(MenuRow), true);

    public MenuRow()
    {
        InitializeComponent();
    }

    public string Icon { get => (string)GetValue(IconProperty); set => SetValue(IconProperty, value); }
    public string Title { get => (string)GetValue(TitleProperty); set => SetValue(TitleProperty, value); }
    public string Subtitle { get => (string)GetValue(SubtitleProperty); set => SetValue(SubtitleProperty, value); }
    public ICommand? Command { get => (ICommand?)GetValue(CommandProperty); set => SetValue(CommandProperty, value); }
    public bool IsDanger { get => (bool)GetValue(IsDangerProperty); set => SetValue(IsDangerProperty, value); }
    public bool ShowDivider { get => (bool)GetValue(ShowDividerProperty); set => SetValue(ShowDividerProperty, value); }

    public bool HasSubtitle => !string.IsNullOrWhiteSpace(Subtitle);
}
