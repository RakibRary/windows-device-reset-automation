using System.Windows;
using System.Windows.Input;
using BreakFix.Core.Security;

namespace BreakFix.Ui;

/// <summary>
/// Asks for the secrets-vault password: either a new one (typed twice) when a backup's vault
/// is created, or the existing one (checked against the vault) when adding to it or restoring.
/// The password is only kept in memory for the session — never written anywhere.
/// </summary>
public partial class PasswordWindow : Window
{
    private readonly bool _confirm;
    private readonly Func<string, string?>? _check;

    /// <summary>The accepted password, or null if the user cancelled.</summary>
    public string? Password { get; private set; }

    private PasswordWindow(string title, string message, string hint, bool confirm, Func<string, string?>? check)
    {
        InitializeComponent();
        _confirm = confirm;
        _check = check;
        TitleText.Text = "// " + title.ToUpperInvariant();
        MessageText.Text = message;
        HintText.Text = hint;
        ConfirmPanel.Visibility = confirm ? Visibility.Visible : Visibility.Collapsed;
        Loaded += (_, _) => Pw1.Focus();
    }

    /// <summary>Asks for a NEW vault password (entered twice). Returns null if cancelled.</summary>
    public static string? AskNew(Window owner, string title, string message)
    {
        var w = new PasswordWindow(title, message,
            $"At least {SecretVault.MinPasswordLength} characters. There is no way to recover a forgotten " +
            "password — write it on the ticket or in your password manager.",
            confirm: true, check: null) { Owner = owner };
        w.ShowDialog();
        return w.Password;
    }

    /// <summary>
    /// Asks for an EXISTING password. <paramref name="check"/> returns null when it's correct,
    /// or an error message to show. Returns null if cancelled.
    /// </summary>
    public static string? AskExisting(Window owner, string title, string message, Func<string, string?> check)
    {
        var w = new PasswordWindow(title, message, "", confirm: false, check: check) { Owner = owner };
        w.ShowDialog();
        return w.Password;
    }

    private void Ok_Click(object sender, RoutedEventArgs e) => TryAccept();

    private void Pw_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter)
        {
            if (_confirm && ReferenceEquals(sender, Pw1)) Pw2.Focus();
            else TryAccept();
            e.Handled = true;
        }
        else if (e.Key == Key.Escape)
        {
            Close();
        }
    }

    private void TryAccept()
    {
        string pw = Pw1.Password;
        string? error;
        if (_confirm)
        {
            error = SecretVault.ValidateNewPassword(pw, Pw2.Password);
        }
        else
        {
            Cursor = Cursors.Wait;
            try { error = pw.Length == 0 ? "Enter the password." : _check?.Invoke(pw); }
            finally { Cursor = Cursors.Arrow; }
        }

        if (error is not null)
        {
            ErrorText.Text = "> " + error;
            ErrorText.Visibility = Visibility.Visible;
            Pw1.SelectAll();
            Pw1.Focus();
            return;
        }

        Password = pw;
        Close();
    }

    private void Cancel_Click(object sender, RoutedEventArgs e) => Close();

    private void Title_MouseDown(object sender, MouseButtonEventArgs e)
    {
        if (e.ButtonState == MouseButtonState.Pressed) DragMove();
    }
}
