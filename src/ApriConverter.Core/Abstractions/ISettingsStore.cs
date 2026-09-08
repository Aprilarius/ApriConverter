using ApriConverter.Core.Models;

namespace ApriConverter.Core.Abstractions;

public interface ISettingsStore
{
    AppSettings Load();
    void Save(AppSettings settings);
}
