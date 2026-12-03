using Microsoft.EntityFrameworkCore;
using WebFormular.Classes;
using WebFormular.Components.UI;

namespace WebFormular.Components.Pages.Documents
{
    public partial class PendingDocumentsOverview
    {
        private List<DocumentBase> Documents { get; set; } = [];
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
            NavigationManager.NavigateTo($"document-overview-pending/edit/{document.Id}");
        }

        protected override async Task OnInitializedAsync()
        {
            try
            {
                this.Documents = await DbContext.GetDocumentsAsync();

            }
            catch (Exception)
            {
                Console.WriteLine("test");
            }
        }
    }
}