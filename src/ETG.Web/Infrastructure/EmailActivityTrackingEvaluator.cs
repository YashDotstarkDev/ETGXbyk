using CMS;
using CMS.ContactManagement;
using CMS.DataEngine;
using CMS.DataProtection;
using CMS.EmailLibrary;

using ETG.Web.Components.ViewComponents.TrackingConsent;
using ETG.Web.Infrastructure;

using Kentico.OnlineMarketing.Web.Mvc;

[assembly: RegisterImplementation(typeof(IEmailActivityTrackingEvaluator), typeof(EmailActivityTrackingEvaluator))]

namespace ETG.Web.Infrastructure;

public class EmailActivityTrackingEvaluator(
    IConsentAgreementService consentAgreementService,
    IInfoProvider<ConsentInfo> consentInfoProvider) : IEmailActivityTrackingEvaluator
{
    public async Task<bool> IsTrackingAllowed(ContactInfo contact, EmailConfigurationInfo emailConfiguration)
    {
        if (contact is null)
        {
            return false;
        }

        ConsentInfo consent = await consentInfoProvider.GetAsync(Constants.CONSENT_AGREE);

        return consent is not null && consentAgreementService.IsAgreed(contact, consent);
    }
}
