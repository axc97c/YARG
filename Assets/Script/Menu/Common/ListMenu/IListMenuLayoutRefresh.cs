namespace YARG.Menu.ListMenu
{
    /// <summary>
    /// Lets a list menu re-sample viewport-dependent state after its viewport was resized externally.
    /// </summary>
    public interface IListMenuLayoutRefresh
    {
        void OnViewportChanged();

        /// <summary>The selected row, or null when the list is empty.</summary>
        BaseViewType SelectedRow { get; }
    }
}
