using System.Collections.Specialized;
using Avalonia.Controls;
using Avalonia.Input;
using ChatApp.ViewModels;

namespace ChatApp.Views;

/// <summary>
/// Uygulamanın ana penceresi. Aynı pencereden sunucu/istemci kontrolü ve canlı sohbet akışını barındırır.
/// </summary>
public partial class MainWindow : Window
{
    public MainWindow()
    {
        InitializeComponent();

        MessageInputBox.KeyDown += OnMessageInputKeyDown;
        DataContextChanged += OnDataContextChanged;

        Closed += (_, _) =>
        {
            if (DataContext is MainWindowViewModel vm)
            {
                vm.Messages.CollectionChanged -= OnMessagesCollectionChanged;
                vm.Dispose();
            }
        };
    }

    private void OnDataContextChanged(object? sender, EventArgs e)
    {
        if (DataContext is MainWindowViewModel vm)
        {
            vm.Messages.CollectionChanged += OnMessagesCollectionChanged;
        }
    }

    private void OnMessagesCollectionChanged(object? sender, NotifyCollectionChangedEventArgs e)
    {
        if (e.Action == NotifyCollectionChangedAction.Add && MessagesListBox.ItemCount > 0)
        {
            MessagesListBox.ScrollIntoView(MessagesListBox.ItemCount - 1);
        }
    }

    private void OnMessageInputKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter && DataContext is MainWindowViewModel vm)
        {
            if (vm.SendMessageCommand.CanExecute(null))
            {
                vm.SendMessageCommand.Execute(null);
                e.Handled = true;
            }
        }
    }
}
