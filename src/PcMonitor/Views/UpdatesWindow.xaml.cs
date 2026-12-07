using System.Collections.ObjectModel;
using System.Windows;
using System.Windows.Threading;
using PcMonitor.Core;

namespace PcMonitor.Views;

public partial class UpdatesWindow : Window
{
    private readonly ObservableCollection<UpdateMessage> _messages = new();
    private UpdateMessage? _release101Message;
    private static readonly DateTimeOffset Release101PublishedAt =
        new(2026, 12, 6, 14, 50, 8, TimeSpan.FromHours(3));

    public UpdatesWindow(string language)
    {
        InitializeComponent();
        MessagesList.ItemsSource = _messages;
        Closed += (_, _) => LocalizationManager.Release(this);
        ApplyLanguage(language);
    }

    public void ApplyLanguage(string language)
    {
        Title = LocalizationManager.T("Обновления", language);
        LocalizationManager.Apply(this, language);
        ApplyReleaseMessage(language);
    }

    private void ApplyReleaseMessage(string language)
    {
        var localizedMessage = new UpdateMessage(
            LocalizationManager.Get(LocalizationKeys.UpdatesRelease101Title, language),
            LocalizationManager.Get(LocalizationKeys.UpdatesRelease101Body, language),
            Release101PublishedAt);

        if (_release101Message is null)
        {
            _release101Message = localizedMessage;
            AddMessage(localizedMessage);
            return;
        }

        int index = _messages.IndexOf(_release101Message);
        if (index >= 0) _messages[index] = localizedMessage;
        _release101Message = localizedMessage;
    }

    public void AddMessage(UpdateMessage message)
    {
        ArgumentNullException.ThrowIfNull(message);
        if (!Dispatcher.CheckAccess())
        {
            Dispatcher.InvokeAsync(() => AddMessage(message), DispatcherPriority.DataBind);
            return;
        }

        int index = 0;
        while (index < _messages.Count && _messages[index].PublishedAt > message.PublishedAt)
            index++;
        _messages.Insert(index, message);
    }
}
