namespace Twin.Tests;

[TestClass]
public class LineBoxTests
{
    // The sizes are the input font (13 px) at 100 - 200 % scaling; at 150 % WinForms' own height is a pixel short.
    [TestMethod]
    [DataRow(13f), DataRow(16.25f), DataRow(19.5f), DataRow(22.75f), DataRow(26f)]
    public void A_field_is_as_high_as_its_text(float px)
    {
        using var font = Ui.Font(px);
        using var field = new FieldBox { Width = 200, Height = 60 };
        field.Font = font;
        field.CreateControl(); _ = field.Input.Handle;
        field.PerformLayout();
        int needed = TextRenderer.MeasureText("gjy", font, Size.Empty, TextFormatFlags.NoPadding).Height;
        Assert.IsGreaterThanOrEqualTo(needed, field.Input.ClientSize.Height);
    }
}
