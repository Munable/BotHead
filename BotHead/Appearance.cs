using System.ComponentModel;
using System.Windows;
using System.Windows.Media;
using Microsoft.Win32;

namespace BotHead;

// Each named brush is shared by XAML and the live controls created in code.
// Changing its color keeps focus, scroll, video subscriptions and input state.
public sealed class Appearance : INotifyPropertyChanged
{
    public static Appearance Shared { get; } = new();
    public event PropertyChangedEventHandler? PropertyChanged;
    bool light = true;
    internal bool IsLight => light;
    internal string Mode { get; private set; } = "system";
    readonly Dictionary<string, (Color Day, Color Night)> colors = new()
    {
        ["Back"] = Pair("#F5F6F8", "#131416"),
        ["Pane"] = Pair("#FFFFFF", "#1D1F22"),
        ["Tile"] = Pair("#EFF1F4", "#282B2F"),
        ["BorderLine"] = Pair("#DFE3E9", "#33373C"),
        ["Ink"] = Pair("#1D242E", "#F4F5F7"),
        ["Sub"] = Pair("#586477", "#B0B8C5"),
        ["Green"] = Pair("#047658", "#62D6B0"),
        ["Blue"] = Pair("#285DC6", "#8DB8FF"),
        ["Amber"] = Pair("#97500E", "#FFBE72"),
        ["Red"] = Pair("#AE342D", "#FF9087"),
        ["Accent"] = Pair("#285BC8", "#8CB5FF"),
        ["OnAccent"] = Pair("#FFFFFF", "#102345"),
        ["Focus"] = Pair("#315FD6", "#8EB2FF"),
        ["AccentSoft"] = Pair("#EAF0FE", "#26354F"),
        ["SuccessSoft"] = Pair("#E4F5EF", "#1A3930"),
        ["CautionSoft"] = Pair("#FFF1DF", "#422F1F"),
        ["DangerSoft"] = Pair("#FEECEB", "#45292D"),
        ["ButtonBase"] = Pair("#EDEFF3", "#303338"),
        ["Hover"] = Pair("#DDE6F3", "#384455"),
        ["Outline"] = Pair("#BFCCD9", "#465061"),
        ["ControlRing"] = Pair("#EA983B", "#FCB064"),
        ["ControlFill"] = Pair("#FFBE69", "#FFBE69"),
        ["Poster"] = Pair("#EBEFF4", "#171A1E"),
        ["Matte"] = Pair("#E9EDF2", "#0C0D0F"),
        ["Glass"] = Pair("#F9FFFFFF", "#FA1D1F23"),
        ["Brand"] = Pair("#1D2C41", "#DAE7FC"),
        ["OnBrand"] = Pair("#FFFFFF", "#182339"),
        ["MutedSoft"] = Pair("#F8F9FB", "#222428"),
        ["ScrollThumb"] = Pair("#C3CCD6", "#536170"),
        ["Invoked"] = Pair("#D7E4FF", "#304F81"),
        ["Notice"] = Pair("#FBF7EF", "#2B231D"),
        ["InputBase"] = Pair("#FFFFFF", "#181A1E"),
    };
    static (Color, Color) Pair(string day, string night) =>
        ((Color)ColorConverter.ConvertFromString(day), (Color)ColorConverter.ConvertFromString(night));
    public Color this[string token] => light ? colors[token].Day : colors[token].Night;

    static bool WindowsLight()
    {
        try
        {
            return Registry.GetValue(@"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize",
                "AppsUseLightTheme", 1) is not 0;
        }
        catch (Exception ex) when (ex is System.Security.SecurityException or UnauthorizedAccessException or System.IO.IOException)
        {
            return true;
        }
    }
    internal void Apply(string? choice)
    {
        Mode = choice is "dark" or "light" ? choice : "system";
        bool next = Mode == "light" || Mode == "system" && WindowsLight();
        if (light == next)
            return;
        light = next;
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs("Item[]"));
        if (Application.Current is { } app)
            foreach (Window w in app.Windows)
                Ui.CaptionTheme(w);
    }
    internal void FollowWindows(Application app, string? choice)
    {
        Apply(choice);
        void Changed(object sender, UserPreferenceChangedEventArgs args)
        {
            if (!app.Dispatcher.HasShutdownStarted)
                app.Dispatcher.InvokeAsync(() => { if (Mode == "system") Apply("system"); });
        }
        SystemEvents.UserPreferenceChanged += Changed;
        app.Exit += (_, _) => SystemEvents.UserPreferenceChanged -= Changed;
    }
}
