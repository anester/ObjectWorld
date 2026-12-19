// The app's own clipboard (SheetGridControl.AppClip) is shared by every grid in the process, as in the app, so tests must not run side by side.
[assembly: CollectionBehavior(DisableTestParallelization = true)]
