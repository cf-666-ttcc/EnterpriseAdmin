using EnterpriseAdmin.Api.Common.Errors;
namespace EnterpriseAdmin.Api.Modules.System.Entities;

public sealed class DictionaryType : IVersionedEntity
{
    [global::System.ComponentModel.DataAnnotations.ConcurrencyCheck]
    public Guid RowVersion { get; set; } = Guid.NewGuid();
    public string ConcurrencyErrorCode => "DICTIONARY_VERSION_CONFLICT";
    public string ConcurrencyErrorTitle => "字典已变更";
    public string ConcurrencyErrorDetail => "数据已被其他人修改，请刷新后重试。";

    public Guid Id { get; set; }
    public string Code { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public string? Description { get; set; }
    public bool IsActive { get; set; } = true;
    public DateTime CreatedAtUtc { get; set; }
    public DateTime UpdatedAtUtc { get; set; }
    public ICollection<DictionaryItem> Items { get; set; } = [];
}

public sealed class DictionaryItem : IVersionedEntity
{
    [global::System.ComponentModel.DataAnnotations.ConcurrencyCheck]
    public Guid RowVersion { get; set; } = Guid.NewGuid();
    public string ConcurrencyErrorCode => "DICTIONARY_ITEM_VERSION_CONFLICT";
    public string ConcurrencyErrorTitle => "字典项已变更";
    public string ConcurrencyErrorDetail => "数据已被其他人修改，请刷新后重试。";

    public Guid Id { get; set; }
    public Guid DictionaryTypeId { get; set; }
    public DictionaryType DictionaryType { get; set; } = null!;
    public string Value { get; set; } = string.Empty;
    public string Label { get; set; } = string.Empty;
    public int SortOrder { get; set; }
    public bool IsActive { get; set; } = true;
    public DateTime CreatedAtUtc { get; set; }
    public DateTime UpdatedAtUtc { get; set; }
}

public sealed class SystemSetting : IVersionedEntity
{
    [global::System.ComponentModel.DataAnnotations.ConcurrencyCheck]
    public Guid RowVersion { get; set; } = Guid.NewGuid();
    public string ConcurrencyErrorCode => "SETTING_VERSION_CONFLICT";
    public string ConcurrencyErrorTitle => "系统参数已变更";
    public string ConcurrencyErrorDetail => "数据已被其他人修改，请刷新后重试。";

    public string Key { get; set; } = string.Empty;
    public string Value { get; set; } = string.Empty;
    public string? Description { get; set; }
    public DateTime UpdatedAtUtc { get; set; }
    public Guid? UpdatedById { get; set; }
}

public sealed class Notification
{
    public Guid Id { get; set; }
    public Guid RecipientId { get; set; }
    public string Title { get; set; } = string.Empty;
    public string? MessageJson { get; set; }
    public string? LinkUrl { get; set; }
    public bool IsRead { get; set; }
    public string? EventKey { get; set; }
    public DateTime CreatedAtUtc { get; set; }
    public DateTime? ReadAtUtc { get; set; }
}
