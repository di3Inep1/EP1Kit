namespace EP1Kit;

public sealed record ContainerTool(DevKind Kind, string Bin, string Version, string Command)
{
    public string Display => Version.Length==0 ? "版本未知" : Version;
}

// Path is the original Linux PATH. A scan contains all candidates, a tab keeps only its choices.
public sealed record ContainerEnvironment(string ContainerId, string Path, ContainerTool[] Tools);

public static class ContainerTools
{
    private static readonly Dictionary<string,string> Commands = new(StringComparer.Ordinal)
    {
        ["java"]="jdk", ["node"]="node", ["go"]="go", ["php"]="php", ["npm"]="npm",
        ["composer"]="composer", ["python"]="python", ["python3"]="python", ["dotnet"]="dotnet",
        ["pnpm"]="pnpm", ["yarn"]="yarn", ["mvn"]="maven", ["gradle"]="gradle", ["git"]="git"
    };

    // Fixed POSIX sh script, using builtins only. Additional paths are quoted positional arguments.
    // Never run a discovered binary or source a profile to obtain a version.
    private const string Probe = """
        printf 'path\t%s\n' "$PATH"
        n=0
        metadata() {
            version=
            file=
            case "$cmd" in
                java) file="$root/release" ;;
                node) file="$root/include/node/node_version.h" ;;
                go) file="$root/VERSION" ;;
                php) file="$root/include/php/main/php_version.h" ;;
                python|python3) file="$root/pyvenv.cfg" ;;
                npm|pnpm|yarn) file="$root/lib/node_modules/$cmd/package.json" ;;
            esac
            [ -n "$file" ] && [ -f "$file" ] && [ -r "$file" ] || return 0
            i=0; major=; minor=; patch=
            while [ "$i" -lt 80 ] && read -r a b c; do
                i=$((i+1))
                case "$cmd:$a:$b" in
                    java:JAVA_VERSION=*) version=${a#*=}; break ;;
                    node:#define:NODE_MAJOR_VERSION) major=$c ;;
                    node:#define:NODE_MINOR_VERSION) minor=$c ;;
                    node:#define:NODE_PATCH_VERSION) patch=$c ;;
                    go:go[0-9]*) version=${a#go}; break ;;
                    php:#define:PHP_VERSION) version=$c; break ;;
                    python*:version:=) version=$c; break ;;
                    *:'"version":':*) version=$b; break ;;
                esac
            done < "$file"
            if [ -n "$major" ] && [ -n "$minor" ] && [ -n "$patch" ]; then version="$major.$minor.$patch"; fi
        }
        probe() {
            dir=${1%/}
            case "$dir" in /*) ;; *) return ;; esac
            [ -d "$dir" ] || return
            root=${dir%/bin}
            n=$((n+1))
            if [ "$n" -gt 256 ]; then printf 'full\n'; exit 0; fi
            for cmd in java node go php npm composer python python3 dotnet pnpm yarn mvn gradle git; do
                [ -f "$dir/$cmd" ] && [ -x "$dir/$cmd" ] || continue
                if [ "$cmd" = python3 ] && [ -x "$dir/python" ]; then continue; fi
                metadata
                printf 'tool\t%s\t%s\t%s\t.\n' "$cmd" "$dir" "$version"
            done
        }
        if [ "$0" = ep1kit-check ]; then
            for p do probe "$p"; done
            printf 'done\n'
            exit 0
        fi
        for extra do probe "$extra"; probe "$extra/bin"; done
        set -f; IFS=:
        set -- $PATH
        unset IFS; set +f
        for p do probe "$p"; done
        for p in "$JAVA_HOME" "$GOROOT" "$PHP_HOME" "$NODE_HOME" "$MAVEN_HOME" "$GRADLE_HOME" \
            /usr/lib/jvm/* /usr/lib64/jvm/* /usr/local/* /opt/* /opt/*/* \
            "$HOME"/.nvm/versions/node/* "$HOME"/.sdkman/candidates/*/* "$HOME"/.pyenv/versions/* \
            "$HOME"/.asdf/installs/*/* "$HOME"/.local/share/mise/installs/*/* \
            "$HOME"/.local/share/fnm/node-versions/*/installation /usr/local/nvm/versions/node/*; do
            [ -n "$p" ] && probe "$p/bin"
        done
        for p in /usr/bin /usr/local/bin "$DOTNET_ROOT" /usr/share/dotnet "$HOME"/.dotnet "$HOME"/.local/bin; do probe "$p"; done
        printf 'done\n'
        """;

    private static bool ValidDirectory(string dir) => dir.Length is >1 and <=1024 && dir[0]=='/' &&
        dir.IndexOfAny([':', '\\']) < 0 && !dir.Any(char.IsControl) && !dir.Split('/').Any(x=>x is "." or "..");

    private static string Version(DevKind kind,string dir,string raw)
    {
        var metadata = raw.Trim('"',',',' ');
        if (Regex.IsMatch(metadata,@"^\d[\dA-Za-z._+-]{0,47}\z")) return metadata;
        // Only infer from a tool-specific directory name or a dedicated version folder.
        var parent = dir.EndsWith("/bin",StringComparison.Ordinal) ? dir[..^4] : dir;
        var leaf = parent[(parent.LastIndexOf('/')+1)..];
        var prefix = kind.Key switch
        {
            "jdk" => @"(?:java|jdk|openjdk|temurin|jre)", "node" => "node(?:js)?",
            "maven" => "(?:apache-)?maven", _ => kind.Key
        };
        return Regex.Match(leaf,@"^(?:"+prefix+@"[-_.]?)?v?(\d+(?:[._]\d+){0,4})(?:$|[-+_])",
            RegexOptions.IgnoreCase|RegexOptions.CultureInvariant).Groups[1].Value;
    }

    public static async Task<ContainerEnvironment> Scan(Options settings, ContainerRow row, string? extra=null,
        CancellationToken ct=default)
    {
        var dirs = (extra ?? "").Split(':',StringSplitOptions.RemoveEmptyEntries|StringSplitOptions.TrimEntries)
            .Select(d=>d.TrimEnd('/')).Distinct(StringComparer.Ordinal).ToArray();
        if (dirs.Length>64 || dirs.Sum(d=>d.Length)>12000 || dirs.Any(d=>!ValidDirectory(d)))
            throw new ArgumentException("请填写容器内的绝对目录，例如 /opt/node-22 或 /opt/node-22/bin。多个目录用冒号分隔。");
        ct.ThrowIfCancellationRequested();
        var current = await DockerManager.Current(settings,row);
        if (!current.Running) throw new InvalidOperationException("请先启动容器，再扫描开发工具。");
        return await Read(current,dirs,false,ct);
    }

    private static async Task<ContainerEnvironment> Read(ContainerRow current,string[] dirs,bool check,CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        var result = await Docker.Run(["exec","--env","ENV=","--env","BASH_ENV=",current.Id,
            "/bin/sh","-c",Probe.Replace("\r",""),check ? "ep1kit-check" : "ep1kit-scan",..dirs],12,ct:ct);
        if (result.Code!=0) throw new IOException("无法扫描容器内的工具，请确认容器正在运行且有 /bin/sh。");
        var lines = result.Output.Replace("\r\n","\n").Split('\n');
        if (lines[^1]=="full") throw new IOException("工具目录过多，请缩小容器中的扫描范围。");
        if (!lines[0].StartsWith("path\t",StringComparison.Ordinal) || lines[^1]!="done")
            throw new IOException("容器未返回完整的工具信息，请重新扫描。");
        var path = lines[0][5..];
        if (path.Length>12000 || path.Any(char.IsControl)) throw new IOException("容器 PATH 格式不受支持。");
        var found = new List<ContainerTool>();
        foreach (string line in lines.Skip(1).SkipLast(1))
        {
            var parts = line.Split('\t');
            if (parts.Length!=5 || parts[0]!="tool" || parts[4]!="." || !ValidDirectory(parts[2]) ||
                !Commands.TryGetValue(parts[1],out var key)) continue;
            var kind = DevTools.Kinds.Single(k=>k.Key==key);
            if (!found.Any(x=>x.Kind==kind && x.Bin==parts[2]))
                found.Add(new(kind,parts[2],Version(kind,parts[2],parts[3]),parts[1]));
        }
        return new(current.Id,path,found.ToArray());
    }

    public static ContainerEnvironment Select(ContainerEnvironment scan,IEnumerable<ContainerTool> choices)
    {
        var selected = choices.Distinct().ToArray();
        if (selected.Any(x=>!scan.Tools.Contains(x)) || selected.Select(x=>x.Kind.Key).Distinct().Count()!=selected.Length)
            throw new InvalidOperationException("容器内的工具已变化，请重新选择版本。");
        // A standalone npm directory may precede Node; incompatible paired bundles cannot
        // both win in PATH. Sort directories by command precedence, rejecting cycles.
        var pending = selected.Select(x=>x.Bin).Distinct().ToList();
        var ordered = new List<ContainerTool>();
        while (pending.Count!=0)
        {
            var first = pending.FirstOrDefault(dir=>!selected.Any(s=>s.Bin!=dir && pending.Contains(s.Bin) &&
                scan.Tools.Any(t=>t.Bin==dir && t.Command==s.Command)));
            if (first==null) throw new InvalidOperationException("所选版本的命令互相覆盖，请选择同一目录的配套工具，或将其中一项恢复为默认。");
            ordered.AddRange(selected.Where(t=>t.Bin==first));
            pending.Remove(first);
        }
        return scan with { Tools=ordered.ToArray() };
    }

    internal static async Task<string[]> VerifiedVariables(ContainerRow row,ContainerEnvironment? env,CancellationToken ct)
    {
        if (env==null || env.Tools.Length==0) return [];
        if (env.ContainerId!=row.Id || env.Tools.Length>DevTools.Kinds.Length || env.Tools.Any(t=>!ValidDirectory(t.Bin)))
            throw new InvalidOperationException("容器不匹配，请重新选择工具版本。");
        // A tab can be reopened after an in-container version upgrade. Check only the
        // selected paths, failing instead of silently using the next program on PATH.
        var current = await Read(row,env.Tools.Select(x=>x.Bin).Distinct().ToArray(),true,ct);
        return Variables(row,Select(current,env.Tools));
    }

    internal static string[] Variables(ContainerRow row,ContainerEnvironment? env)
    {
        if (env==null || env.Tools.Length==0) return [];
        if (env.ContainerId!=row.Id || env.Path.Length>12000 || env.Path.Any(char.IsControl))
            throw new InvalidOperationException("容器不匹配，请重新选择工具版本。");
        var variables = new List<string>();
        var bins = new List<string>();
        foreach (var t in env.Tools)
        {
            if (!ValidDirectory(t.Bin) || !Commands.TryGetValue(t.Command,out var key) ||
                !DevTools.Kinds.Any(k=>k.Key==key && k==t.Kind))
                throw new InvalidOperationException("容器内的工具路径无效，请重新扫描。");
            if (!bins.Contains(t.Bin)) bins.Add(t.Bin);
            if (t.Kind.HomeKey is string name)
            {
                var home = t.Bin.EndsWith("/bin",StringComparison.Ordinal) && t.Kind.Key!="dotnet" ? t.Bin[..^4] : t.Bin;
                // System commands are often symlinks to a layout managed by the distribution.
                if (home is not ("" or "/usr" or "/usr/local") && t.Bin is not ("/usr/bin" or "/usr/local/bin" or "/bin"))
                    variables.Add(name+"="+home);
            }
        }
        variables.Add("PATH="+string.Join(':',bins.Concat(env.Path.Split(':').Where(p=>!bins.Contains(p)))));
        return variables.ToArray();
    }
}
