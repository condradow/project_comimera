using Microsoft.AspNetCore.Components;
using MudBlazor;
using WebFormular.Classes;
using WebFormular.Classes.Elements;
using WebFormular.Services;

namespace WebFormular.Components.Pages.Templates
{
    public partial class CreateNewTemplate
    {
        /// <summary>Vorlage, die bearbeitet wird. null = neue Vorlage.</summary>
        [Parameter]
        public Guid? Id { get; set; }

        // Id der gespeicherten Vorlage, null solange sie noch nicht in der Datenbank steht
        private Guid? SavedId { get; set; }
        private bool IsLoading { get; set; }
        private bool IsSaving { get; set; }
        private string? LoadError { get; set; }
        private bool _initialized;
        private Guid? _loadedId;

        private DocumentBase Template { get; set; } = NewTemplate();

        private static DocumentBase NewTemplate() => new()
        {
            Id = Guid.NewGuid(),
            CreatedOn = DateTime.Now,
            ModifiedOn = DateTime.Now,
            Title = string.Empty,
            Description = string.Empty
        };

        // Beide Routen nutzen dieselbe Instanz, daher bei jedem Wechsel der Id neu laden
        protected override async Task OnParametersSetAsync()
        {
            if (_initialized && _loadedId == Id)
                return;

            _initialized = true;
            _loadedId = Id;
            SavedId = Id;
            LoadError = null;
            Template = NewTemplate();

            if (Id is not { } id)
                return;

            IsLoading = true;
            try
            {
                if (await DBContext.GetTemplateAsync(id) is { } template)
                    Template = template;
                else
                    LoadError = "Diese Vorlage existiert nicht.";
            }
            catch (Exception ex)
            {
                Console.WriteLine(ex);
                LoadError = "Die Vorlage konnte nicht geladen werden.";
            }
            finally
            {
                IsLoading = false;
            }
        }

        private ElementDefinition? SelectedDefinition { get; set; }


        private void AddElement()
        {
            if (SelectedDefinition is null)
                return;

            if (Activator.CreateInstance(SelectedDefinition.ModelType)
                is not ElementBase element)
                return;

            element.Document = Template;
            element.DocumentId = Template.Id;
            element.Title = SelectedDefinition.Name;

            Template.Elements.Add(element);

            SelectedDefinition = null;
        }


        private void RemoveElement(int index)
        {
            Template.Elements.RemoveAt(index);
        }


        private Type GetComponentType(ElementBase element)
        {
            var definition = ElementRegistry.Elements
                .FirstOrDefault(x => x.ModelType == element.GetType());

            if (definition is null)
                throw new InvalidOperationException(
                    $"Für {element.GetType().Name} wurde keine Komponente registriert.");

            return definition.ComponentType;
        }


        private Dictionary<string, object?> GetParameters(ElementBase element)
        {
            return new Dictionary<string, object?>
            {
                ["Model"] = element
            };
        }


        private async Task SaveTemplate()
        {
            if (IsSaving)
                return;

            IsSaving = true;
            try
            {
                var userId = (await AuthenticationStateProvider.GetUserIdAsync()).ToString();

                if (SavedId is null)
                {
                    SavedId = await DBContext.CreateTemplateAsync(Template, userId);
                }
                else if (!await DBContext.UpdateTemplateAsync(Template, userId))
                {
                    Snackbar.Add("Die Vorlage existiert nicht mehr.", Severity.Error);
                    return;
                }

                Snackbar.Add("Vorlage gespeichert.", Severity.Success);
            }
            catch (Exception ex)
            {
                Console.WriteLine($"Fehler beim Speichern: {ex.Message}");
                Snackbar.Add("Speichern fehlgeschlagen.", Severity.Error);
            }
            finally
            {
                IsSaving = false;
            }
        }
    }
}