using System.Windows;
using System.Windows.Threading;

namespace DynamicIsland.Services;

public sealed class WpfUiDispatcher : IUiDispatcher
{
    private readonly Dispatcher _dispatcher = Application.Current.Dispatcher;

    public void Post(Action action) => _dispatcher.BeginInvoke(action);
}
