using System.Collections;
using System.Windows;
using System.Windows.Controls;
using Microsoft.Win32;
using MouseCore.Models;

namespace MouseCore.Controls;

public partial class ButtonActionEditor : UserControl
{
    public static readonly DependencyProperty TitleProperty =
        DependencyProperty.Register(nameof(Title), typeof(string), typeof(ButtonActionEditor),
            new PropertyMetadata("Action", (d, e) => ((ButtonActionEditor)d).TitleText.Text = e.NewValue?.ToString() ?? "Action"));

    public static readonly DependencyProperty ActionTypesSourceProperty =
        DependencyProperty.Register(nameof(ActionTypesSource), typeof(IEnumerable), typeof(ButtonActionEditor),
            new PropertyMetadata(null, (d, e) => ((ButtonActionEditor)d).ActionTypeCombo.ItemsSource = e.NewValue as IEnumerable));

    public static readonly DependencyProperty AllowHoldOptionProperty =
        DependencyProperty.Register(nameof(AllowHoldOption), typeof(bool), typeof(ButtonActionEditor),
            new PropertyMetadata(true, (d, e) => ((ButtonActionEditor)d).HoldCheckBox.Visibility = (bool)e.NewValue ? Visibility.Visible : Visibility.Collapsed));

    public string Title
    {
        get => (string)GetValue(TitleProperty);
        set => SetValue(TitleProperty, value);
    }

    public IEnumerable? ActionTypesSource
    {
        get => (IEnumerable?)GetValue(ActionTypesSourceProperty);
        set => SetValue(ActionTypesSourceProperty, value);
    }

    public bool AllowHoldOption
    {
        get => (bool)GetValue(AllowHoldOptionProperty);
        set => SetValue(AllowHoldOptionProperty, value);
    }

    public ButtonActionEditor()
    {
        InitializeComponent();
    }

    private void RecordKey_Click(object sender, RoutedEventArgs e)
    {
        if (DataContext is ButtonBinding binding && sender is Button btn && Window.GetWindow(this) is MainWindow mainWin)
        {
            mainWin.BeginRecordBindingKey(binding, btn);
        }
    }

    private void BrowseApp_Click(object sender, RoutedEventArgs e)
    {
        if (DataContext is not ButtonBinding binding)
            return;

        var dialog = new OpenFileDialog
        {
            Title = "Select Application or Script",
            Filter = "Applications (*.exe;*.bat;*.cmd;*.lnk)|*.exe;*.bat;*.cmd;*.lnk|All Files (*.*)|*.*"
        };
        if (dialog.ShowDialog() == true)
        {
            binding.AppPath = dialog.FileName;
        }
    }

    private void ClearTargetProfile_Click(object sender, RoutedEventArgs e)
    {
        if (DataContext is ButtonBinding binding)
            binding.TargetProfileName = "";
    }
}
