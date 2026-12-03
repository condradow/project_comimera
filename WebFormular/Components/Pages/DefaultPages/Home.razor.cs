using WebFormular.Classes;
using WebFormular.Services;

namespace WebFormular.Components.Pages.DefaultPages
{
    public partial class Home
    {
        //TODO per Rolle Ausblenden
        private DocumentStatusCounts? Counts { get; set; }
        private bool LoadFailed { get; set; }

        protected override async Task OnInitializedAsync()
        {
            try
            {
                this.Counts = await DbContext.GetStatusCountsAsync(await AuthenticationStateProvider.GetUserIdAsync());
            }
            catch (Exception ex)
            {
                Console.WriteLine(ex);
                LoadFailed = true;
            }
        }
    }
}
