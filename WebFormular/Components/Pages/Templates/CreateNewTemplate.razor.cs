using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Routing;
using MudBlazor;
using WebFormular.Classes;
using WebFormular.Classes.Elements;
using WebFormular.Classes.Elements.FinalSigningElement;
using WebFormular.Data;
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
        private string _savedSnapshot = string.Empty;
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
            ShowErrors = false;
            Template = NewTemplate();
            EnsureSigningElement();
            _savedSnapshot = CreateSnapshot();

            if (Id is not { } id)
                return;

            IsLoading = true;
            try
            {
                if (await DBContext.GetTemplateAsync(id) is { } template)
                {
                    Template = template;

                    // Nach dem Snapshot, damit eine Ergänzung als ungespeicherte Änderung gilt
                    _savedSnapshot = CreateSnapshot();
                    EnsureSigningElement();
                }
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

        // Title und Description sind in der Datenbank nvarchar(200)
        private const int MaxTextLength = 200;

        // Fehler erst nach dem ersten Speicherversuch anzeigen
        private bool ShowErrors { get; set; }
        private bool TitleMissing => string.IsNullOrWhiteSpace(Template.Title);

        // Pflichtelement: in jeder Vorlage vorhanden, nicht entfernbar und immer am Ende
        private FinalSigningElement? SigningElement => Template.Elements.OfType<FinalSigningElement>().LastOrDefault();

        // Jedes Element darf nur einmal vorkommen
        private List<ElementDefinition> AvailableDefinitions => ElementRegistry.Elements
            .Where(x => !IsUsed(x))
            .ToList();

        // Nur bei älteren Vorlagen möglich
        private List<string> DuplicateNames => Template.Elements
            .GroupBy(x => x.GetType())
            .Where(x => x.Count() > 1)
            .Select(x => GetDefinition(x.First()).Name)
            .ToList();

        private bool IsUsed(ElementDefinition definition) =>
            Template.Elements.Any(x => x.GetType() == definition.ModelType);

        private void EnsureSigningElement()
        {
            if (SigningElement is { } signing)
            {
                Template.Elements.Remove(signing);
                Template.Elements.Add(signing);
                return;
            }

            AddElement(ElementRegistry.Elements.First(x => x.ModelType == typeof(FinalSigningElement)), Template.Elements.Count);
        }

        private void AddElement(ElementDefinition definition, int position)
        {
            if (IsUsed(definition))
                return;

            if (Activator.CreateInstance(definition.ModelType)
                is not ElementBase element)
                return;

            element.Document = Template;
            element.DocumentId = Template.Id;
            element.Title = definition.Name;

            Template.Elements.Insert(Math.Min(position, Template.Elements.Count), element);
        }

        private void RemoveElement(int index)
        {
            Template.Elements.RemoveAt(index);
        }

        private void MoveElement(int index, int offset)
        {
            var target = index + offset;
            if (target < 0 || target >= Template.Elements.Count)
                return;

            (Template.Elements[index], Template.Elements[target]) = (Template.Elements[target], Template.Elements[index]);
        }

        private static ElementDefinition GetDefinition(ElementBase element) =>
            ElementRegistry.Elements.FirstOrDefault(x => x.ModelType == element.GetType())
            ?? throw new InvalidOperationException(
                $"Für {element.GetType().Name} wurde keine Komponente registriert.");

        private static Dictionary<string, object?> GetParameters(ElementBase element)
        {
            return new Dictionary<string, object?>
            {
                ["Model"] = element
            };
        }

        // Inhalt der Vorlage als Text, um ungespeicherte Änderungen zu erkennen
        private string CreateSnapshot() =>
            string.Join('\n', Template.Elements
                .Select(WebFormularDatabase.SerializeElement)
                .Prepend(Template.Description)
                .Prepend(Template.Title));

        private bool HasUnsavedChanges() => !IsLoading && LoadError is null && CreateSnapshot() != _savedSnapshot;

        private async Task ConfirmLeaveAsync(LocationChangingContext context)
        {
            if (!HasUnsavedChanges())
                return;

            var leave = await DialogService.ShowMessageBoxAsync(
                "Ungespeicherte Änderungen",
                "Die Vorlage wurde noch nicht gespeichert. Seite trotzdem verlassen?",
                yesText: "Verlassen", cancelText: "Hier bleiben");

            if (leave != true)
                context.PreventNavigation();
        }

        private async Task SaveTemplate()
        {
            if (IsSaving)
                return;

            ShowErrors = true;
            var error = TitleMissing ? "Bitte einen Titel eingeben."
                : SigningElement is null ? "Die Unterschriften fehlen in der Vorlage."
                : DuplicateNames.Count > 0 ? "Bitte entferne die doppelten Elemente."
                : Template.Elements.Count == 1 ? "Bitte mindestens ein weiteres Element hinzufügen."
                : null;

            if (error is not null)
            {
                Snackbar.Add(error, Severity.Warning);
                return;
            }

            IsSaving = true;
            try
            {
                var userId = (await AuthenticationStateProvider.GetUserIdAsync()).ToString();
                var snapshot = CreateSnapshot();

                if (SavedId is null)
                {
                    SavedId = await DBContext.CreateTemplateAsync(Template, userId);
                }
                else if (!await DBContext.UpdateTemplateAsync(Template, userId))
                {
                    Snackbar.Add("Die Vorlage existiert nicht mehr.", Severity.Error);
                    return;
                }

                _savedSnapshot = snapshot;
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
