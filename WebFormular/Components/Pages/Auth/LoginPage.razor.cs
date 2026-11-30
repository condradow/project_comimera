using System.ComponentModel.DataAnnotations;
using Microsoft.JSInterop;
using Microsoft.AspNetCore.Components;
using MudBlazor;

namespace WebFormular.Components.Pages.Auth
{
    public partial class LoginPage(IJSRuntime JS, NavigationManager Navigation)
    {
        private MudForm? _form;
        private MudForm? _signupForm;

        private string _username = string.Empty;
        private string _email = string.Empty;
        private string _password = string.Empty;
        private string _passwordConfirm = string.Empty;
        private string _error = string.Empty;

        private bool _isLoading;
        private bool _isSignup;

        private bool _isShow;
        private InputType PasswordInput = InputType.Password;
        private string PasswordInputIcon = Icons.Material.Filled.VisibilityOff;

        private async Task Login()
        {
            await _form!.Validate();

            if (!_form.IsValid)
                return;

            _isLoading = true;
            _error = string.Empty;

            try
            {
                var module = await JS.InvokeAsync<IJSObjectReference>("import", "./js/auth.js");

                bool success;

                try
                {
                    success = await module.InvokeAsync<bool>(
                        "login", _username, _password);
                }
                finally
                {
                    await module.DisposeAsync();
                }

                if (!success)
                {
                    _error = "Benutzername oder Passwort falsch.";
                    return;
                }

                Navigation.NavigateTo("/", forceLoad: true);
            }
            catch (JSException)
            {
                _error = "Beim Login ist ein Fehler aufgetreten.";
            }
            finally
            {
                _isLoading = false;
            }
        }

        private async Task Signup()
        {
            await _signupForm!.Validate();

            if (!_signupForm.IsValid)
                return;

            _isLoading = true;
            _error = string.Empty;

            try
            {
                var module = await JS.InvokeAsync<IJSObjectReference>("import", "./js/auth.js");

                string? error;

                try
                {
                    error = await module.InvokeAsync<string?>(
                        "signup", _username.Trim(), _email.Trim(), _password);
                }
                finally
                {
                    await module.DisposeAsync();
                }

                if (error is not null)
                {
                    _error = error;
                    return;
                }

                // Benutzer ist nach dem Signup direkt angemeldet (Cookie gesetzt)
                Navigation.NavigateTo("/", forceLoad: true);
            }
            catch (JSException)
            {
                _error = "Bei der Registrierung ist ein Fehler aufgetreten.";
            }
            finally
            {
                _isLoading = false;
            }
        }

        private void SwitchMode(bool signup)
        {
            _isSignup = signup;
            _error = string.Empty;
            _password = string.Empty;
            _passwordConfirm = string.Empty;
        }

        // Gleiche Regeln wie im /auth/signup Endpoint (Program.cs)
        private static string? ValidateUsername(string? value)
        {
            var length = value?.Trim().Length ?? 0;
            return length is < 3 or > 50
                ? "Der Benutzername muss zwischen 3 und 50 Zeichen lang sein."
                : null;
        }

        private static string? ValidateEmail(string? value)
        {
            if (string.IsNullOrWhiteSpace(value))
                return null;

            return new EmailAddressAttribute().IsValid(value.Trim())
                ? null
                : "Bitte eine gültige E-Mail-Adresse eingeben.";
        }

        private static string? ValidatePassword(string? value) =>
            (value?.Length ?? 0) < 8
                ? "Das Passwort muss mindestens 8 Zeichen lang sein."
                : null;

        private string? ValidatePasswordConfirm(string? value) =>
            value != _password
                ? "Die Passwörter stimmen nicht überein."
                : null;

        private void TogglePasswordVisibility()
        {
            if (_isShow)
            {
                _isShow = false;
                PasswordInputIcon = Icons.Material.Filled.VisibilityOff;
                PasswordInput = InputType.Password;
            }
            else
            {
                _isShow = true;
                PasswordInputIcon = Icons.Material.Filled.Visibility;
                PasswordInput = InputType.Text;
            }
        }
    }
}
