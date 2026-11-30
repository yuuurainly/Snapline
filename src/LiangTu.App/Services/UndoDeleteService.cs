namespace LiangTu.App.Services;

/// <summary>
/// 跟踪一张「已从绳线移除、尚未真正删除」的图片，让 UI 的撤销按钮
/// 与超时提交共享同一个待处理状态，避免两边各自维护标志位。
/// </summary>
public sealed class UndoDeleteService
{
    private Guid? _pendingImageId;

    public Guid? PendingImageId => _pendingImageId;

    public bool Begin(Guid imageId)
    {
        if (_pendingImageId == imageId)
        {
            return false;
        }

        _pendingImageId = imageId;
        return true;
    }

    /// <summary>撤销指定图片；只有与当前待处理项一致时才返回 true。</summary>
    public bool TryUndo(Guid imageId)
    {
        if (_pendingImageId != imageId)
        {
            return false;
        }

        _pendingImageId = null;
        return true;
    }

    /// <summary>取出并清空待处理项，供超时后真正执行删除。</summary>
    public Guid? TakePending()
    {
        var pending = _pendingImageId;
        _pendingImageId = null;
        return pending;
    }

    public void Clear() => _pendingImageId = null;
}
