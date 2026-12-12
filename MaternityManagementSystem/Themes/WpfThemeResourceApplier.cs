using System.Windows;

namespace MaternityManagementSystem.Themes;

public interface IThemeResourceApplier
{
    void Apply(EffectiveTheme theme);
}

public sealed class WpfThemeResourceApplier : IThemeResourceApplier
{
    private const string PaletteMarkerKey = "GolddieThemePaletteMarker";
    private readonly ResourceDictionary _applicationResources;

    public WpfThemeResourceApplier(ResourceDictionary applicationResources)
    {
        ArgumentNullException.ThrowIfNull(applicationResources);
        _applicationResources = applicationResources;

    }

    public void Apply(EffectiveTheme theme)
    {
        if (!Enum.IsDefined(theme)) throw new ArgumentOutOfRangeException(nameof(theme));
        var palette = new ResourceDictionary
        {
            Source = new Uri(
                $"pack://application:,,,/MaternityManagementSystem;component/Themes/{theme}Theme.xaml",
                UriKind.Absolute)
        };

        int currentPaletteIndex = -1;
        for (int index = 0;
             index < _applicationResources.MergedDictionaries.Count;
             index++)
        {
            if (_applicationResources.MergedDictionaries[index]
                .Contains(PaletteMarkerKey))
            {
                currentPaletteIndex = index;
                break;
            }
        }

        if (currentPaletteIndex >= 0)
        {
            _applicationResources.MergedDictionaries[currentPaletteIndex] = palette;
        }
        else
        {
            _applicationResources.MergedDictionaries.Add(palette);
        }

    }
}
