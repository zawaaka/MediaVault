using System.Windows;
using System.Windows.Controls;
using MediaVault.Services;

namespace MediaVault.Views;

/// <summary>Боковой блок выбора подпапки со счётчиками и мгновенным поиском.</summary>
public partial class FolderPanelControl : UserControl
{
    private IReadOnlyList<FolderEntry> _allFolders = Array.Empty<FolderEntry>();
    private bool _suppressEvent;

    public event Action? SelectionChanged;

    public string SelectedFolder => (FoldersList.SelectedItem as FolderEntry)?.Path ?? "";

    public FolderPanelControl()
    {
        InitializeComponent();
    }

    public void SetFolders(IReadOnlyList<FolderEntry> folders)
    {
        _allFolders = folders;
        ApplySearch();
    }

    public void Reset()
    {
        _suppressEvent = true;
        FolderSearch.Text = "";
        if (FoldersList.Items.Count > 0)
            FoldersList.SelectedIndex = 0;
        _suppressEvent = false;
    }

    private void ApplySearch()
    {
        var currentPath = SelectedFolder;
        var q = FolderSearch.Text.Trim();
        var list = string.IsNullOrEmpty(q)
            ? _allFolders.ToList()
            : _allFolders.Where(f => string.IsNullOrEmpty(f.Path) ||
                                     f.Path.Contains(q, StringComparison.OrdinalIgnoreCase)).ToList();

        _suppressEvent = true;
        FoldersList.ItemsSource = list;
        var match = list.FindIndex(f => f.Path == currentPath);
        FoldersList.SelectedIndex = match >= 0 ? match : (list.Count > 0 ? 0 : -1);
        _suppressEvent = false;
    }

    private void OnSearchChanged(object sender, TextChangedEventArgs e)
    {
        SearchHint.Visibility = FolderSearch.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
        ApplySearch();
    }

    private void OnFolderSelected(object sender, SelectionChangedEventArgs e)
    {
        if (_suppressEvent) return;
        SelectionChanged?.Invoke();
    }
}
