using AwAUI;
using AwAUI.Desktop;
using AwAUI.UI;

return AwAppBuilder.Create()
    .UseWindow(w =>
    {
        w.Title = "AwAUI TextArea - Korean IME";
        w.Size = new Size(640, 300);
    })
    .Run<Repro>(args);

public sealed class Repro : Component
{
    protected override Node Build() => new TextArea
    {
        Style = "width:100%;height:300px;font-size:24px;padding:16px;"
    };
}
