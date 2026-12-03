using Microsoft.AspNetCore.Components.Routing;
using WebFormular.Services;

namespace WebFormular.Components.Layout
{
    public partial class NavMenu
    {
        //TODO Nur Links anzeigen für die entsprechende Rolle

        private int PendingCount { get; set; }

        protected override async Task OnInitializedAsync()
        {
            NavigationManager.LocationChanged += OnLocationChanged;
            await LoadPendingCountAsync();
        }

        // Zahl bei jedem Seitenwechsel aktualisieren
        private void OnLocationChanged(object? sender, LocationChangedEventArgs e) =>
            _ = InvokeAsync(async () =>
            {
                await LoadPendingCountAsync();
                StateHasChanged();
            });

        private async Task LoadPendingCountAsync()
        {
            try
            {
                var userId = await AuthenticationStateProvider.GetUserIdAsync();
                PendingCount = (await DBContext.GetStatusCountsAsync(userId)).Pending;
            }
            catch (Exception ex)
            {
                // Das Menü muss auch ohne Datenbank funktionieren
                Console.WriteLine(ex);
                PendingCount = 0;
            }
        }

        public void Dispose() => NavigationManager.LocationChanged -= OnLocationChanged;
    }
}
