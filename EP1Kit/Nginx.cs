namespace EP1Kit;

public static class Nginx
{
    public static void PrepareSite(Storage store, InstallRecord spec, List<string> args, bool restore)
    {
        string root = spec.InstanceDirectory ?? throw new InvalidOperationException("没有站点目录。"), html = Path.Combine(root, "www"), conf = Path.Combine(root, "conf.d");
        if (restore && (!Directory.Exists(html) || !Directory.Exists(conf))) throw new IOException("归档站点文件夹不存在。");
        Directory.CreateDirectory(html); Directory.CreateDirectory(conf);
        string config = Path.Combine(conf, "default.conf"), index = Path.Combine(html, "index.html");
        if (!restore && !File.Exists(config)) File.WriteAllText(config, """
            server {
                listen 80;
                server_name localhost;
                root /usr/share/nginx/html;
                index index.html;
                location / {
                    try_files $uri $uri/ =404;
                }
            }
            """);
        if (!restore && !File.Exists(index)) File.WriteAllText(index, $$"""
            <!doctype html><html lang="zh-CN"><meta charset="utf-8"><title>EP1Kit · Nginx</title>
            <style>body{background:#f2f6fa;color:#172e42;font:16px/1.7 "Microsoft YaHei UI",sans-serif;display:grid;place-items:center;min-height:96vh}main{padding:44px 58px;background:white;border-radius:20px;box-shadow:0 15px 50px #142b4510}b{color:#087962;letter-spacing:2px}h1{font-size:32px}code{color:#097b65}</style>
            <main><b>EP1KIT &nbsp; / &nbsp; NGINX</b><h1>站点已就绪</h1><p>当前实例 <code>{{spec.Name}}</code> 正在提供 Web 服务。</p><p>从服务详情打开网站目录，替换 <code>index.html</code> 即可发布本地页面。</p></main></html>
            """);
        args.AddRange(["--mount",$"type=bind,source={html},target=/usr/share/nginx/html,readonly",
            "--mount",$"type=bind,source={conf},target=/etc/nginx/conf.d,readonly"]);
    }
    public static async Task<string> Test(Instance x, bool reload = false)
    {
        if (x.Package.Key != "nginx") throw new InvalidOperationException("请选择 Nginx。");
        if (x.Origin == Origin.Docker)
        {
            if (!x.Running) throw new InvalidOperationException("请先启动容器。");
            string msg = (await Docker.Run(["exec", x.ControlId, "nginx", "-t"])).Require();
            if (reload) (await Docker.Run(["exec", x.ControlId, "nginx", "-s", "reload"])).Require();
            return msg;
        }
        throw new InvalidOperationException("此实例由 Windows 服务管理。");
    }
}

