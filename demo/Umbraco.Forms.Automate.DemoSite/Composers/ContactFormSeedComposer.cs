using Umbraco.Cms.Core.Composing;
using Umbraco.Cms.Core;
using Umbraco.Cms.Core.Services;
using Umbraco.Cms.Core.Events;
using Umbraco.Cms.Core.Notifications;
using Umbraco.Forms.Core.Models;
using Umbraco.Forms.Core.Services;

namespace Umbraco.Forms.Automate.DemoSite.Composers;

/// <summary>
/// Seeds the Contact form that Clean's contact page renders, so /contact/ works on a fresh database.
/// </summary>
public class ContactFormSeedComposer : IComposer
{
    public void Compose(IUmbracoBuilder builder)
        => builder.AddNotificationHandler<UmbracoApplicationStartedNotification, ContactFormSeedHandler>();
}

/// <summary>
/// Inserts the Contact form once; later starts find it by id and do nothing.
/// </summary>
public class ContactFormSeedHandler : INotificationHandler<UmbracoApplicationStartedNotification>
{
    // The id hard-coded in Views/contact.cshtml.
    private static readonly Guid ContactFormId = Guid.Parse("f2709e6c-5dff-4611-b653-8e2b73f1dee1");

    private const string TextfieldTypeId = Umbraco.Forms.Core.Constants.FieldTypes.Textfield;
    private const string TextareaTypeId = Umbraco.Forms.Core.Constants.FieldTypes.Textarea;

    private readonly IRuntimeState _runtimeState;
    private readonly IFormService _formService;
    private readonly ILogger<ContactFormSeedHandler> _logger;

    public ContactFormSeedHandler(IRuntimeState runtimeState, IFormService formService, ILogger<ContactFormSeedHandler> logger)
    {
        _runtimeState = runtimeState;
        _formService = formService;
        _logger = logger;
    }

    public void Handle(UmbracoApplicationStartedNotification notification)
    {
        if (_runtimeState.Level != RuntimeLevel.Run || _formService.Exists(ContactFormId))
        {
            return;
        }

        var form = new Form
        {
            Id = ContactFormId,
            Name = "Contact form",
            Pages =
            [
                new Page
                {
                    FieldSets =
                    [
                        new FieldSet
                        {
                            Id = Guid.NewGuid(),
                            Containers =
                            [
                                new FieldsetContainer
                                {
                                    Width = 12,
                                    Fields =
                                    [
                                        CreateField("name", "Name", TextfieldTypeId),
                                        CreateField("email", "Email", TextfieldTypeId),
                                        CreateField("message", "Message", TextareaTypeId),
                                    ],
                                },
                            ],
                        },
                    ],
                },
            ],
        };

        _formService.Insert(form, null);
        _logger.LogInformation("Seeded the demo Contact form ({FormId}).", ContactFormId);
    }

    private static Field CreateField(string alias, string caption, string fieldTypeId) => new()
    {
        Id = Guid.NewGuid(),
        Alias = alias,
        Caption = caption,
        FieldTypeId = new Guid(fieldTypeId),
        Mandatory = true,
    };
}
