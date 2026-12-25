using AwAUI;
using AwAUI.Desktop;
using Mica;

return AwAppBuilder.Create()
    .UseWindow(w => { w.Title = "Mica"; w.Size = new Size(1040, 820); w.MinWidth = 560; w.MinHeight = 380; })
    .Run<Workspace>(args);
