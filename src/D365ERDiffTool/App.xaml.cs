using System.IO;
using System.Windows;
using D365ERDiffTool.ViewModels;
using D365ERDiffTool.Views;

namespace D365ERDiffTool;

public partial class App : Application
{
    /// <summary>
    /// Two paths on the command line open already compared, so the tool can be wired to a "compare
    /// with" shortcut or driven from a script that has just exported both versions.
    /// </summary>
    protected override async void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        var viewModel = new MainViewModel();

        var files = e.Args.Where(File.Exists).Take(2).ToArray();
        if (files.Length == 2)
        {
            viewModel.LeftPath = files[0];
            viewModel.RightPath = files[1];
        }

        var window = new MainWindow { DataContext = viewModel };
        MainWindow = window;
        window.Show();

        if (files.Length == 2) await viewModel.CompareAsync();
    }
}
