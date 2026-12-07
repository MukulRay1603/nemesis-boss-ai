// Player study (Study.cs): reads the endpoint and the page query from the hosting page.
// The page sets window.NEMESIS_STUDY_URL; if it is missing or empty, the study stays off.
mergeInto(LibraryManager.library, {
  NemesisStudyUrl: function () {
    var s = (typeof window !== "undefined" && window.NEMESIS_STUDY_URL) ? String(window.NEMESIS_STUDY_URL) : "";
    var size = lengthBytesUTF8(s) + 1;
    var buf = _malloc(size);
    stringToUTF8(s, buf, size);
    return buf;
  },
  NemesisPageQuery: function () {
    var s = (typeof window !== "undefined" && window.location) ? String(window.location.search || "") : "";
    var size = lengthBytesUTF8(s) + 1;
    var buf = _malloc(size);
    stringToUTF8(s, buf, size);
    return buf;
  }
});
