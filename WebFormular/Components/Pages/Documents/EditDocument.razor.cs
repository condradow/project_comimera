using Microsoft.AspNetCore.Components;
using WebFormular.Classes;

namespace WebFormular.Components.Pages.Documents;

public partial class EditDocument
{
    [Parameter]
    public Guid Id { get; set; }

    // Zurück zu der Liste, aus der der Antrag geöffnet wurde
    private string BackHref => NavigationManager.ToBaseRelativePath(NavigationManager.Uri).Split('/')[0];

    private DocumentBase? Document { get; set; }
    private bool IsLoading { get; set; } = true;
    private bool LoadFailed { get; set; }

    protected override async Task OnInitializedAsync()
    {
        try
        {
            this.Document = await DBContext.GetDocumentAsync(Id);
        }
        catch (Exception ex)
        {
            Console.WriteLine(ex);
            LoadFailed = true;
        }
        finally
        {
            IsLoading = false;
        }
    }
}
