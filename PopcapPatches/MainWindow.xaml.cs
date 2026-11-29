using System.Windows;

namespace PopcapPatches
{
  public partial class MainWindow : Window
  {
    private readonly MainWindowVM vm;

    public MainWindow()
    {
      InitializeComponent();
      vm = new MainWindowVM(this);
      DataContext = vm;
      Loaded += async (sender, e) => await vm.LoadGames();
    }

    private async void Fix_Click(object sender, RoutedEventArgs e) => await vm.FixSelected();

    private async void Undo_Click(object sender, RoutedEventArgs e) => await vm.UndoSelected();

    private void Play_Click(object sender, RoutedEventArgs e) => vm.PlaySelected();

    private async void AddFile_Click(object sender, RoutedEventArgs e) => await vm.AddFile();

    private async void Refresh_Click(object sender, RoutedEventArgs e) => await vm.LoadGames();

    private async void CopyReport_Click(object sender, RoutedEventArgs e) => await vm.CopyReport();

    private void Log_TextChanged(object sender, System.Windows.Controls.TextChangedEventArgs e) =>
      (sender as System.Windows.Controls.TextBox)?.ScrollToEnd();

    private async void Window_Drop(object sender, DragEventArgs e)
    {
      if (!e.Data.GetDataPresent(DataFormats.FileDrop)) return;
      if (e.Data.GetData(DataFormats.FileDrop) is string[] files && files.Length > 0)
        await vm.AddFile(files[0]);
    }
  }
}
