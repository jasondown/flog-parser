#r "nuget: FParsec"

open System
open FParsec

module LogDomain =

    type UserState = unit
    type Parser<'t> = Parser<'t, UserState>

    type LogLevel =
        | Info
        | Warning
        | Error

    type Log =
        { Level: LogLevel
          LoggedAt: DateTimeOffset
          ErrorCode: int option
          Message: string }

    type LogParseError =
        | ParseFailure of string
        | ValidationFailure of string

    type ParsedLine =
        { OriginalLine: string
          Result: Result<Log, LogParseError> }

module LogParsers =

    open LogDomain

    let pWs1: Parser<unit> = skipMany1 (skipChar ' ')
    let pBrL: Parser<unit> = skipChar '['
    let pBrR: Parser<unit> = skipChar ']'

    let pErrorId: Parser<int> =
        pBrL >>. pint32 .>> pBrR

    let pMessage: Parser<string> =
        restOfLine false

    let pLogLevel: Parser<LogLevel> =
        let pErrorLevel = pstring "Error" >>% Error
        let pWarningLevel = pstring "Warning" >>% Warning
        let pInfoLevel = pstring "Info" >>% Info

        pBrL >>. choice [ pErrorLevel; pWarningLevel; pInfoLevel ] .>> pBrR

    let tryCreateDateOnly year month day =
        try
            Some(DateOnly(year, month, day))
        with _ ->
            None

    let pDateTimeOffset: Parser<DateTimeOffset> =

        let pDay =
            pint32 >>= fun d ->
                if d >= 1 && d <= 31 then preturn d
                else fail "Day must be between 1 and 31"

        let pMonth =
            pint32 >>= fun m ->
                if m >= 1 && m <= 12 then preturn m
                else fail "Month must be between 1 and 12"

        let pYear = pint32

        let pDateTemp =
            pDay .>> pchar '/'
            .>>. pMonth .>> pchar '/'
            .>>. pYear .>> pWs1

        let pDate =
            pDateTemp >>= fun ((day, month), year) ->
                let maxDays = DateTime.DaysInMonth(year, month)
                if day > maxDays then
                    fail $"Day {day} is invalid for month {month} in year {year} (max {maxDays})"
                else
                    match tryCreateDateOnly year month day with
                    | Some date -> preturn date
                    | None -> fail "Invalid date"

        let pHour =
            pint32 >>= fun h ->
                if h >= 0 && h <= 23 then preturn h
                else fail "Hour must be between 0 and 23"

        let pMinute =
            pint32 >>= fun m ->
                if m >= 0 && m <= 59 then preturn m
                else fail "Minute must be between 0 and 59"

        let pSecond =
            pint32 >>= fun s ->
                if s >= 0 && s <= 59 then preturn s
                else fail "Second must be between 0 and 59"

        let pTimeOnly =
            pHour .>> pchar ':'
            .>>. pMinute .>> pchar ':'
            .>>. pSecond
            |>> fun ((hour, minute), second) -> TimeOnly(hour, minute, second)

        pBrL >>. attempt (
            pDate >>= fun date ->
            pTimeOnly >>= fun time ->
            let dt = DateTime(date.Year, date.Month, date.Day, time.Hour, time.Minute, time.Second)
            preturn (DateTimeOffset(dt))
        ) .>> pBrR

    let mkLog dto level maybeErrorCode msg =
        match level, maybeErrorCode with
        | Error, None ->
            Result.Error "Log level is Error, but no error code was found."
        | (Info | Warning), Some _ ->
            Result.Error "Error code found for a non-Error log level."
        | _ ->
            Result.Ok
                { Level = level
                  LoggedAt = dto
                  ErrorCode = maybeErrorCode
                  Message = msg }

    let pLogEntry: Parser<Result<Log, string>> =
        pipe4
            (pDateTimeOffset .>> spaces)
            (pLogLevel .>> spaces)
            (opt (pErrorId .>> spaces))
            pMessage
            mkLog

module LogProcessing =

    open LogDomain
    open LogParsers

    let parseLine (line: string) : ParsedLine =
        let result =
            match run pLogEntry line with
            | Success (Result.Ok log, _, _) ->
                Result.Ok log
            | Success (Result.Error msg, _, _) ->
                Result.Error (ValidationFailure msg)
            | Failure (msg, _, _) ->
                Result.Error (ParseFailure msg)

        { OriginalLine = line
          Result = result }

    let parseLines (lines: seq<string>) : ParsedLine list =
        lines |> Seq.map parseLine |> Seq.toList

    let successes (parsedLines: seq<ParsedLine>) : Log list =
        parsedLines
        |> Seq.choose (fun parsed ->
            match parsed.Result with
            | Result.Ok log -> Some log
            | Result.Error _ -> None)
        |> Seq.toList

    let failures (parsedLines: seq<ParsedLine>) : (string * LogParseError) list =
        parsedLines
        |> Seq.choose (fun parsed ->
            match parsed.Result with
            | Result.Ok _ -> None
            | Result.Error err -> Some (parsed.OriginalLine, err))
        |> Seq.toList

    let filterByLevels (levels: Set<LogLevel>) (logs: seq<Log>) : Log list =
        logs
        |> Seq.filter (fun log -> Set.contains log.Level levels)
        |> Seq.toList

    let infos (logs: seq<Log>) : Log list =
        filterByLevels (set [ Info ]) logs

    let warnings (logs: seq<Log>) : Log list =
        filterByLevels (set [ Warning ]) logs

    let errors (logs: seq<Log>) : Log list =
        filterByLevels (set [ Error ]) logs

    let warningsAndErrors (logs: seq<Log>) : Log list =
        filterByLevels (set [ Warning; Error ]) logs

module Demo =

    open LogDomain
    open LogProcessing

    let testLog =
        [ "[22/01/2017 08:45:22] [Info] This line contains interesting information."
          "[22/01/2017 08:56:15] [Info] So does this line."
          "Some weird unformatted line. Not really interesting anyway."
          "[22/01/2017 12:34:56] [Warning] The time is strange. Be warned!"
          "[22/01/2017 22:22:22] [Error] [18] Error code 18 hehe!"
          "[23/01/2017 14:12:47] [Info] All things seem normal again."
          "Yet another weird line."
          "[23/01/2017 12:11:21] [Warning] Heed my warning!"
          "[23/01/2017 16:49:11] [Error] [42] You didn't heed my warning!"
          "[23/01/2017 16:49:12] [Error] This should fail because it has no error code."
          "[23/01/2017 16:50:00] [Info] [99] This should fail because Info can't have an error code." ]

    // Core parsing
    let parsed = parseLines testLog

    // Partition results
    let validLogs = successes parsed
    let badLines = failures parsed

    // Query helpers
    let infoLogs = infos validLogs
    let warningLogs = warnings validLogs
    let errorLogs = errors validLogs
    let importantLogs = warningsAndErrors validLogs

    // Generic filter helper
    let infoAndWarningLogs = filterByLevels (set [ Info; Warning ]) validLogs
    let allLogsViaFilter = filterByLevels (set [ Info; Warning; Error ]) validLogs

    // Optional: print everything so each binding is clearly exercised in FSI output
    printfn "=== Parsed lines ==="
    parsed |> List.iter (printfn "%A")

    printfn "\n=== Valid logs ==="
    validLogs |> List.iter (printfn "%A")

    printfn "\n=== Failures ==="
    badLines |> List.iter (printfn "%A")

    printfn "\n=== Info logs ==="
    infoLogs |> List.iter (printfn "%A")

    printfn "\n=== Warning logs ==="
    warningLogs |> List.iter (printfn "%A")

    printfn "\n=== Error logs ==="
    errorLogs |> List.iter (printfn "%A")

    printfn "\n=== Warnings and Errors ==="
    importantLogs |> List.iter (printfn "%A")

    printfn "\n=== Info and Warnings (via filterByLevels) ==="
    infoAndWarningLogs |> List.iter (printfn "%A")

    printfn "\n=== All logs (via filterByLevels) ==="
    allLogsViaFilter |> List.iter (printfn "%A")

