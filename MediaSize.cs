namespace Twin;

// How large a local picture or video is (width x height in pixels) and its EXIF orientation, read from the header of the file by Windows' property system
// (what Explorer's Details pane shows), without loading it. Windows says the size as the picture is shown (a photo taken upright is taller than wide,
// whatever its EXIF orientation). Used only by ShellThumbnail: Thumbnails decides which files may be asked (never a file that is not on the disk) and keeps the answers.
internal static class MediaSize
{
    // A blocking call for a pool thread; 0, 0 = the file does not say.
    public static (int W, int H, int Orient) Read(string path)
    {
        try
        {
            using var store = PropertyStore.Open(path, false);
            if (store == null) return (0, 0, 0);
            int w = store.Number("System.Image.HorizontalSize"), h = store.Number("System.Image.VerticalSize");
            if (w <= 0 || h <= 0) { w = store.Number("System.Video.FrameWidth"); h = store.Number("System.Video.FrameHeight"); }
            if (w <= 0 || h <= 0) return (0, 0, 0);
            return (w, h, store.Number("System.Photo.Orientation"));      // (the size is already as shown: measured, a JPEG of 2592 x 1944 with orientation 6 is 1944 x 2592 here)
        }
        catch { return (0, 0, 0); }
    }
}
