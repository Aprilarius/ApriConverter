using CommunityToolkit.Mvvm.ComponentModel;

namespace Apriconverter.Desktop;

public partial class MainViewModel
{
    public IReadOnlyList<AppLanguage> InterfaceLanguages => UiText.Languages;
    [ObservableProperty] private AppLanguage selectedLanguage = UiText.Languages.First(x => x.Code == UiText.Current.LanguageCode);
    [ObservableProperty] private string languageMessage = "";
    partial void OnSelectedLanguageChanged(AppLanguage value)
    {
        if (value == null) return;
        try { new LanguagePreferences(dataFolder).Save(value.Code); LanguageMessage = ""; }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException) { LanguageMessage = "Язык изменён только для текущего запуска: " + error.Message; }
        UiText.Current.SetLanguage(value.Code);
    }
}
