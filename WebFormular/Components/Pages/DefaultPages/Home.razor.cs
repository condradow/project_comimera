using WebFormular.Classes;

namespace WebFormular.Components.Pages.DefaultPages
{
    public partial class Home
    {
        //TODO per Rolle Ausblenden
        private DocumentStatusCounts? Counts { get; set; }

        protected override async Task OnInitializedAsync()
        {
            try
            {
                this.Counts = await DbContext.GetStatusCountsAsync();
            }
            catch (Exception)
            {
                this.Counts = new DocumentStatusCounts(0, 0, 0, 0);
            }
        }
    }
}
