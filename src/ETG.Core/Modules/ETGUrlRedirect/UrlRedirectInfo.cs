using System;
using System.Data;
using CMS;
using CMS.DataEngine;
using CMS.Helpers;
using ETG.Core.Modules;

[assembly: RegisterObjectType(typeof(UrlRedirectInfo), UrlRedirectInfo.OBJECT_TYPE)]

namespace ETG.Core.Modules;

/// <summary>
/// Data container class for <see cref="UrlRedirectInfo"/> (table: ETG_UrlRedirect).
/// </summary>
public partial class UrlRedirectInfo :
    AbstractInfo<UrlRedirectInfo, IInfoProvider<UrlRedirectInfo>>,
    IInfoWithId,
    IInfoWithGuid
{
    public const string OBJECT_TYPE = "etg.urlredirect";

    public static readonly ObjectTypeInfo TYPEINFO = new(
        providerType: typeof(IInfoProvider<UrlRedirectInfo>),
        objectType: OBJECT_TYPE,
        objectClassName: "ETG.UrlRedirect",
        idColumn: nameof(UrlRedirectID),
        timeStampColumn: nameof(UrlRedirectLastModified),
        guidColumn: nameof(UrlRedirectGUID),
        codeNameColumn: null,
        displayNameColumn: nameof(SystemUrl),
        binaryColumn: null,
        parentIDColumn: null,
        parentObjectType: null)
    {
        TouchCacheDependencies = true,
        DefaultOrderBy = $"{nameof(UrlRedirectID)} DESC",
        ContinuousIntegrationSettings =
        {
            Enabled = true
        }
    };

    [DatabaseField]
    public virtual int UrlRedirectID
    {
        get => ValidationHelper.GetInteger(GetValue(nameof(UrlRedirectID)), 0);
        set => SetValue(nameof(UrlRedirectID), value);
    }

    [DatabaseField]
    public virtual Guid UrlRedirectGUID
    {
        get => ValidationHelper.GetGuid(GetValue(nameof(UrlRedirectGUID)), Guid.Empty);
        set => SetValue(nameof(UrlRedirectGUID), value);
    }

    [DatabaseField]
    public virtual string SystemUrl
    {
        get => ValidationHelper.GetString(GetValue(nameof(SystemUrl)), string.Empty);
        set => SetValue(nameof(SystemUrl), value);
    }

    [DatabaseField]
    public virtual string NewUrl
    {
        get => ValidationHelper.GetString(GetValue(nameof(NewUrl)), string.Empty);
        set => SetValue(nameof(NewUrl), value);
    }

    [DatabaseField]
    public virtual bool IsEnabled
    {
        get => ValidationHelper.GetBoolean(GetValue(nameof(IsEnabled)), true);
        set => SetValue(nameof(IsEnabled), value);
    }

    [DatabaseField]
    public virtual DateTime UrlRedirectLastModified
    {
        get => ValidationHelper.GetDateTime(GetValue(nameof(UrlRedirectLastModified)), DateTimeHelper.ZERO_TIME);
        set => SetValue(nameof(UrlRedirectLastModified), value);
    }

    protected override void DeleteObject() => Provider.Delete(this);

    protected override void SetObject() => Provider.Set(this);

    public UrlRedirectInfo() : base(TYPEINFO) { }

    public UrlRedirectInfo(DataRow dr) : base(TYPEINFO, dr) { }
}
