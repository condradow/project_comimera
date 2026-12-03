using Microsoft.AspNetCore.Components;
using Microsoft.EntityFrameworkCore;
using MudBlazor;
using WebFormular.Classes;
using WebFormular.Components.UI;

namespace WebFormular.Components.Pages.Templates;

public partial class TemplateOverview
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

    private Task<bool> DeleteDocument(DocumentBase document) => DBContext.DeleteTemplateAsync(document.Id);

    private async Task OpenPreview(DocumentBase document)
    {
        if (await DocumentPreviewDialog.ShowAsync(DialogService, document, showStatus: false))
            OpenEdit(document);
    }

    private void OpenEdit(DocumentBase document)
    {
        NavigationManager.NavigateTo($"template-overview/edit/{document.Id}");
    }

    protected override async Task OnInitializedAsync()
    {
        try
        {
            this.Documents = await DBContext.GetTemplatesAsync();

        }
        catch (Exception ex)
        {
            Console.WriteLine(ex);
            Snackbar.Add("Die Vorlagen konnten nicht geladen werden.", Severity.Error);
        }
        finally
        {
            IsLoading = false;
        }
    }
}