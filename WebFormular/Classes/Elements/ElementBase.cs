
namespace WebFormular.Classes.Elements
{
    public abstract class ElementBase
    {
        /// <summary>
        /// Id der Zeile in dbo.Elements bzw. dbo.TemplateElements.
        /// Guid.Empty = noch nicht gespeichert. Wird nicht ins JSON geschrieben.
        /// </summary>
        public Guid Id { get; set; }

        public string Title { get; set; }
        public DocumentBase Document { get; set; } = null!;
        public Guid DocumentId { get; set; }
    }
}
