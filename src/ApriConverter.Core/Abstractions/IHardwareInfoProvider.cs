using ApriConverter.Core.Models;

namespace ApriConverter.Core.Abstractions;

public interface IHardwareInfoProvider
{
    HardwareInfo GetHardwareInfo();
}
