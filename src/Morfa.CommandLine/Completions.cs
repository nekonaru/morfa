// Shell completion scripts for the morfa command, generated from the same command and option lists.

namespace Morfa.CommandLine;

internal static class Completions
{
    private static readonly string[] OptionList =
        ["-t", "-p", "-o", "-r", "-q", "--to", "--preset", "--output", "--recursive", "--quality", "--overwrite", "--skip",
            "--json", "--json-events", "--quiet", "--dry-run", "--fix", "--move-originals",
            "--keep-dates", "--zip", "--settle", "--help", "--version"];

    private static readonly string[] ValueOptions = ["--to", "--preset", "--output", "--quality", "--settle"];

    private static string Commands => string.Join(' ', CliOptions.Commands);
    private static string Options => string.Join(' ', OptionList);

    public static string Script(string shell) => shell switch
    {
        "powershell" => PowerShell.Replace("@@COMMANDS@@", string.Join("', '", CliOptions.Commands))
            .Replace("@@OPTIONS@@", string.Join("', '", OptionList)),
        "bash" => Bash.Replace("@@WORDS@@", Commands + " " + Options),
        "zsh" => Zsh.Replace("@@COMMANDS@@", string.Join(' ', CliOptions.Commands.Select(c => c + ":command")))
            .Replace("@@OPTIONS@@", string.Join(' ', OptionList.Select(o => ValueOptions.Contains(o) ? o + ":value:" : o))),
        _ => "",
    };

    private const string PowerShell = """
        Register-ArgumentCompleter -CommandName morfa -ScriptBlock {
            param($wordToComplete, $commandAst, $cursorPosition)
            @('@@COMMANDS@@') + @('@@OPTIONS@@') |
                Where-Object { $_ -like "$wordToComplete*" } |
                ForEach-Object { [System.Management.Automation.CompletionResult]::new($_, $_, 'ParameterValue', $_) }
        }

        """;

    private const string Bash = """
        _morfa_complete() {
            local cur="${COMP_WORDS[COMP_CWORD]}"
            COMPREPLY=( $(compgen -W "@@WORDS@@" -- "$cur") )
        }
        complete -F _morfa_complete morfa

        """;

    private const string Zsh = """
        #compdef morfa
        _morfa() {
            local -a commands=(@@COMMANDS@@)
            local -a options=(@@OPTIONS@@)
            _arguments $options[@] '*::commands:->cmds'
            case $state in
                cmds) _describe 'command' commands ;;
            esac
        }
        _morfa "$@"

        """;
}
