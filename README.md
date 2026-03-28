# Log Parser Utility

## Background

I wrote a [blog post](https://jason-down.com/2017/01/24/f-pattern-matching-part-2-active-patterns/) many moons ago about F# active patterns, and near the end of that post I created a very rudimentary log parser. I thought it would be fun to explore creating the same parser in a much more robust fashion using the [FParsec library](https://github.com/stephan-tolksdorf/fparsec) (which unfortunately looks like it has not been updated since late 2022 at the time of writing this). This utility was intended as a way to help me learn the library.

## Summary

This F# script implements a structured log file parser using the FParsec combinator library. It parses log entries containing timestamps (with full date/time validation including leap years), severity levels, optional error codes, and free-text messages. The parser uses `Result` types instead of exceptions for error handling, cleanly separating parse failures (junk lines) from validation failures (structurally valid but semantically invalid entries), and provides composable query functions for filtering logs by severity level.

## Module Structure

The code is organized into four modules with clear separation of concerns:

| Module | Purpose |
|--------|---------|
| `LogDomain` | Defines all types: domain models (`LogLevel`, `Log`), error types (`LogParseError`), and parsing wrapper types (`ParsedLine`) |
| `LogParsers` | Contains all FParsec parser combinators and the validation function `mkLog` that enforces business rules via `Result` |
| `LogProcessing` | Provides pure functions for orchestrating parsing (`parseLine`, `parseLines`) and querying/filtering results (`successes`, `failures`, `filterByLevels`, etc.) |
| `Demo` | Exercises the full pipeline with test data, demonstrating parsing, partitioning, and various filtering queries |

## Types

```mermaid
classDiagram
    namespace LogDomain {
        class LogLevel {
            <<discriminated union>>
            Info
            Warning
            Error
        }

        class Log {
            <<record>>
            +LogLevel Level
            +DateTimeOffset LoggedAt
            +int option ErrorCode
            +string Message
        }

        class LogParseError {
            <<discriminated union>>
            ParseFailure of string
            ValidationFailure of string
        }

        class ParsedLine {
            <<record>>
            +string OriginalLine
            +Result~Log, LogParseError~ Result
        }
    }

    Log --> LogLevel : Level
    ParsedLine --> Log : on success
    ParsedLine --> LogParseError : on failure
```

| Type | Module | Description |
|------|--------|-------------|
| `LogLevel` | `LogDomain` | Discriminated union representing log severity: `Info`, `Warning`, or `Error` |
| `Log` | `LogDomain` | Record containing a complete parsed log entry: severity level, timestamp, optional error code, and message |
| `LogParseError` | `LogDomain` | Discriminated union distinguishing between `ParseFailure` (FParsec couldn't parse the line) and `ValidationFailure` (parsed but failed business rules) |
| `ParsedLine` | `LogDomain` | Wrapper pairing the original input string with its `Result<Log, LogParseError>` for traceability |
| `UserState` | `LogDomain` | Type alias for `unit`; required by FParsec but unused |
| `Parser<'t>` | `LogDomain` | Type alias for FParsec's `Parser<'t, UserState>` |

## Parser Components

| Parser | Module | Description |
|--------|--------|-------------|
| `pWs1` | `LogParsers` | Skips one or more space characters |
| `pBrL` / `pBrR` | `LogParsers` | Skip left `[` and right `]` bracket characters |
| `pErrorId` | `LogParsers` | Parses a bracketed integer error code, e.g., `[42]` → `42` |
| `pMessage` | `LogParsers` | Captures the remainder of the line as the log message string |
| `pLogLevel` | `LogParsers` | Parses a bracketed log level keyword, e.g., `[Error]` → `LogLevel.Error` |
| `pDateTimeOffset` | `LogParsers` | Parses `[dd/mm/yyyy hh:mm:ss]` with full validation (day ranges, month ranges, leap years) into a `DateTimeOffset` |
| `mkLog` | `LogParsers` | Validation function that enforces business rules (Error level requires error code; Info/Warning forbid it) and returns `Result<Log, string>` |
| `pLogEntry` | `LogParsers` | Top-level parser combining all components via `pipe4`, producing `Result<Log, string>` |

## Processing Functions

| Function | Module | Signature | Description |
|----------|--------|-----------|-------------|
| `parseLine` | `LogProcessing` | `string → ParsedLine` | Parses a single line, mapping FParsec results and validation errors into the `ParsedLine` wrapper |
| `parseLines` | `LogProcessing` | `seq<string> → ParsedLine list` | Parses all lines in a sequence |
| `successes` | `LogProcessing` | `seq<ParsedLine> → Log list` | Extracts only successfully parsed and validated logs |
| `failures` | `LogProcessing` | `seq<ParsedLine> → (string * LogParseError) list` | Extracts failed lines paired with their error type |
| `filterByLevels` | `LogProcessing` | `Set<LogLevel> → seq<Log> → Log list` | Filters logs by a set of desired severity levels |
| `infos` | `LogProcessing` | `seq<Log> → Log list` | Shortcut: filters to `Info` only |
| `warnings` | `LogProcessing` | `seq<Log> → Log list` | Shortcut: filters to `Warning` only |
| `errors` | `LogProcessing` | `seq<Log> → Log list` | Shortcut: filters to `Error` only |
| `warningsAndErrors` | `LogProcessing` | `seq<Log> → Log list` | Shortcut: filters to `Warning` and `Error` |

## Architecture

```mermaid
flowchart LR
    LogDomain["LogDomain<br/>Types & Models"]
    LogParsers["LogParsers<br/>FParsec Combinators"]
    LogProcessing["LogProcessing<br/>Orchestration & Queries"]
    Demo["Demo<br/>Test Execution"]
    
    LogDomain --> LogParsers
    LogDomain --> LogProcessing
    LogParsers --> LogProcessing
    LogProcessing --> Demo
    
    style LogDomain fill:#e3f2fd,stroke:#1976d2,stroke-width:2px,color:#0d1b2a
    style LogParsers fill:#fff3e0,stroke:#f57c00,stroke-width:2px,color:#0d1b2a
    style LogProcessing fill:#e8f5e9,stroke:#388e3c,stroke-width:2px,color:#0d1b2a
    style Demo fill:#fce4ec,stroke:#c2185b,stroke-width:2px,color:#0d1b2a
```

## Parsing Workflow

```mermaid
sequenceDiagram
    participant Caller
    participant LogProcessing
    participant FParsec as FParsec (run)
    participant pLogEntry
    participant pDateTimeOffset
    participant pLogLevel
    participant pErrorId
    participant pMessage
    participant mkLog

    Caller->>LogProcessing: parseLines(lines)
    loop For each line
        LogProcessing->>LogProcessing: parseLine(line)
        LogProcessing->>FParsec: run pLogEntry line

        FParsec->>pLogEntry: Begin parsing

        pLogEntry->>pDateTimeOffset: Parse [dd/mm/yyyy hh:mm:ss]
        alt Valid date/time
            pDateTimeOffset-->>pLogEntry: DateTimeOffset
        else Invalid format or values
            pDateTimeOffset-->>FParsec: Parser failure
            FParsec-->>LogProcessing: Failure(errorMsg)
            LogProcessing-->>LogProcessing: ParsedLine with Error(ParseFailure)
        end

        pLogEntry->>pLogLevel: Parse [InfoError]
        pLogLevel-->>pLogEntry: LogLevel

        pLogEntry->>pErrorId: opt: try parse [errorCode]
        pErrorId-->>pLogEntry: int option

        pLogEntry->>pMessage: Parse rest of line
        pMessage-->>pLogEntry: string

        pLogEntry->>mkLog: Validate(dto, level, errorCode, msg)

        alt Error level + no error code
            mkLog-->>pLogEntry: Result.Error "missing error code"
            pLogEntry-->>FParsec: Success(Result.Error)
            FParsec-->>LogProcessing: Result.Error
            LogProcessing-->>LogProcessing: ParsedLine with Error(ValidationFailure)
        else Non-Error level + has error code
            mkLog-->>pLogEntry: Result.Error "unexpected error code"
            pLogEntry-->>FParsec: Success(Result.Error)
            FParsec-->>LogProcessing: Result.Error
            LogProcessing-->>LogProcessing: ParsedLine with Error(ValidationFailure)
        else Valid combination
            mkLog-->>pLogEntry: Result.Ok Log
            pLogEntry-->>FParsec: Success(Result.Ok Log)
            FParsec-->>LogProcessing: Result.Ok Log
            LogProcessing-->>LogProcessing: ParsedLine with Ok(Log)
        end
    end
    LogProcessing-->>Caller: ParsedLine list
```
