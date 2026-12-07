// Device pixels per CSS pixel of the game canvas (the page caps devicePixelRatio, so read it back
// from the canvas itself). Used by UiKit.AdaptiveScale to size the UI in CSS pixels.
mergeInto(LibraryManager.library, {
  NemesisPixelRatio: function () {
    var c = Module.canvas;
    if (!c || !c.clientWidth) return 1;
    return c.width / c.clientWidth;
  }
});
