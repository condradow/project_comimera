using MudBlazor;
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
        var parameters = new DialogParameters<DocumentPreviewDialog>
        {
            { x => x.Document, document }
        };

        var options = new DialogOptions { MaxWidth = MaxWidth.Medium, FullWidth = true, CloseButton = true };

        await DialogService.ShowAsync<DocumentPreviewDialog>(document.Title, parameters, options);
    }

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
