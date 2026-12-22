////////////////////////////////////////////////////////////////////////////////////////
//
// RelaxVersioner - Git tag/branch based, full-automatic version generator.
// Copyright (c) Kouji Matsui (@kozy_kekyo, @kekyo@mi.kekyo.net)
//
// Licensed under Apache-v2: https://opensource.org/licenses/Apache-2.0
//
////////////////////////////////////////////////////////////////////////////////////////

using System;

namespace RelaxVersioner;

public readonly struct Result
{
    public readonly Version Version;
    public readonly string ShortVersion;
    public readonly Version SafeVersion;
    public readonly string IntDateVersion;
    public readonly string EpochIntDateVersion;
    public readonly string CommitId;
    public readonly string[] Tags;
    public readonly string? Branch;
    public readonly DateTimeOffset Date;
    public readonly string Author;
    public readonly string Committer;

    /// <summary>The original commit message with its line endings, or null if no commit was found.</summary>
    public readonly string? Message;

    public readonly string? Subject;
    public readonly string? Body;

    /// <summary>Initializes the version and Git metadata for a project.</summary>
    /// <param name="version">The calculated version.</param>
    /// <param name="shortVersion">The short version string.</param>
    /// <param name="safeVersion">The file version derived from the commit date.</param>
    /// <param name="intDateVersion">The integer date version.</param>
    /// <param name="epochIntDateVersion">The epoch-based integer date version.</param>
    /// <param name="commitId">The commit identifier.</param>
    /// <param name="branch">The current branch, if available.</param>
    /// <param name="tags">The tags pointing to the commit.</param>
    /// <param name="date">The commit date, or the generation date if no commit was found.</param>
    /// <param name="author">The author signature.</param>
    /// <param name="committer">The committer signature.</param>
    /// <param name="message">The complete message as stored in Git.</param>
    /// <param name="subject">The subject extracted from the message.</param>
    /// <param name="body">The body extracted from the message.</param>
    public Result(Version version, string shortVersion, Version safeVersion,
        string intDateVersion, string epochIntDateVersion,
        string commitId,
        string? branch, string[] tags, DateTimeOffset date,
        string author, string committer,
        string? message, string? subject, string? body)
    {
        this.Version = version;
        this.ShortVersion = shortVersion;
        this.SafeVersion = safeVersion;
        this.IntDateVersion = intDateVersion;
        this.EpochIntDateVersion = epochIntDateVersion;
        this.CommitId = commitId;
        this.Branch = branch;
        this.Tags = tags;
        this.Date = date;
        this.Author = author;
        this.Committer = committer;
        this.Message = message;
        this.Subject = subject;
        this.Body = body;
    }
}
