using System.Windows;
using System.Windows.Controls;
using MediaVault.Services;

namespace MediaVault.Views;

/// <summary>Выдвижная панель расширенных фильтров (годы, форматы, размер).</summary>
public partial class FilterBarControl : UserControl
{
    private bool _suppress;

    public event Action? Changed;
    public event Action? ResetAllRequested;

    public FilterBarControl()
    {
        InitializeComponent();
        SetCatalog(new FilterCatalog(
            Array.Empty<FolderEntry>(),
            new[] { new FilterChoice("", "Все годы") },
            new[] { new FilterChoice("", "Все форматы") }));
    }

    public int? SelectedYear =>
        int.TryParse((YearBox.SelectedItem as FilterChoice)?.Value, out var y) ? y : null;

    public string SelectedExtension => (ExtBox.SelectedItem as FilterChoice)?.Value ?? "";

    public long SelectedMinSize =>
        long.TryParse((SizeBox.SelectedItem as ComboBoxItem)?.Tag?.ToString(), out var s) ? s : 0;

    public void SetCatalog(FilterCatalog catalog)
    {
        _suppress = true;
        YearBox.ItemsSource = catalog.Years;
        YearBox.SelectedIndex = 0;
        ExtBox.ItemsSource = catalog.Extensions;
        ExtBox.SelectedIndex = 0;
        SizeBox.SelectedIndex = 0;
        _suppress = false;
    }

    public void Reset()
    {
        _suppress = true;
        YearBox.SelectedIndex = 0;
        ExtBox.SelectedIndex = 0;
        SizeBox.SelectedIndex = 0;
        _suppress = false;
        Changed?.Invoke();
    }

    private void OnSelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!_suppress && IsInitialized)
            Changed?.Invoke();
    }

    private void OnReset(object sender, RoutedEventArgs e)
    {
        Reset();
        ResetAllRequested?.Invoke();
    }
}
