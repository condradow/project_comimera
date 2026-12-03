using MudBlazor;
using WebFormular.Classes;
using WebFormular.Components.UI;
using WebFormular.Services;

namespace WebFormular.Components.Pages.Documents
{
    public partial class PersonalDocumentOverview
    {
        private List<DocumentBase> Documents { get; set; } = [];
        private bool IsLoading { get; set; } = true;
        private string SearchString { get; set; } = string.Empty;
        private DocumentBase? SelectedDocument { get; set; }

        private Func<DocumentBase, bool> QuickFilter => document =>
        {
            if (string.IsNullOrWhiteSpace(SearchString))
                return true;

            if (document.Title?.Contains(
                    SearchString,
                    StringComparison.OrdinalIgnoreCase) == true)
                return true;

            if (document.Description?.Contains(
                    SearchString,
                    StringComparison.OrdinalIgnoreCase) == true)
                return true;

            if (document.CreatedBy?.Contains(
                    SearchString,
                    StringComparison.OrdinalIgnoreCase) == true)
                return true;

            if (document.ModifiedBy?.Contains(
                    SearchString,
                    StringComparison.OrdinalIgnoreCase) == true)
                return true;

            return false;
        };

        private Task<bool> DeleteDocument(DocumentBase document) => DbContext.DeleteDocumentAsync(document.Id);

        private async Task OpenPreview(DocumentBase document)
        {
            if (await DocumentPreviewDialog.ShowAsync(DialogService, document))
                OpenEdit(document);
        }

        private void OpenEdit(DocumentBase document)
        {
            NavigationManager.NavigateTo($"document-overview-personal/edit/{document.Id}");
        }

        protected override async Task OnInitializedAsync()
        {
            try
            {
                var userId = await AuthenticationStateProvider.GetUserIdAsync();
                this.Documents = await DbContext.GetDocumentsByCreatorAsync(userId.ToString());
            }
            catch (Exception ex)
            {
                Console.WriteLine(ex);
                Snackbar.Add("Deine Anträge konnten nicht geladen werden.", Severity.Error);
            }
            finally
            {
                IsLoading = false;
            }
        }
    }
}