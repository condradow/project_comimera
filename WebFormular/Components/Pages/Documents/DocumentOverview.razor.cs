using WebFormular.Classes;
using WebFormular.Components.UI;

namespace WebFormular.Components.Pages.Documents;

public partial class DocumentOverview
{
    private List<DocumentBase> Documents { get; set; } = [];
    private bool IsLoading { get; set; } = true;
    private bool sideIsLoading { get; set; } = false;

    private async Task OpenPreview(DocumentBase document)
    {
        if (await DocumentPreviewDialog.ShowAsync(DialogService, document))
            OpenEdit(document);
    }

    private void OpenEdit(DocumentBase document)
    {
        NavigationManager.NavigateTo($"document-overview/edit/{document.Id}");
    }

    private Task<bool> DeleteDocument(DocumentBase document) => DBContext.DeleteDocumentAsync(document.Id);

    protected override async Task OnInitializedAsync()
    {
        this.sideIsLoading = true;
        try
        {
            this.Documents = await DBContext.GetDocumentsAsync();

        }
        catch (Exception)
        {
            Console.WriteLine("test");
        }
        finally
        {
            IsLoading = false;
            this.sideIsLoading = false;
        }
    }
}
