<p align="center">
  <img alt="Umbraco Automate" src="./assets/logo-128.png" width="128">
</p>

# Umbraco.Forms.Automate

Umbraco Forms triggers and actions for [Umbraco Automate](https://umbraco.com/products/umbraco-automate/).

## Overview

Umbraco.Forms.Automate is a provider package that connects [Umbraco Forms](https://umbraco.com/products/umbraco-forms/) to Umbraco Automate, exposing form submission and record management events as first-class triggers and actions in Automate flows — for example, posting to a channel when a form is submitted, or exporting entries on a schedule.

## Key Features

- **2 triggers** — react to form submission and entry approval events, with optional per-form filtering
- **3 actions** — submit form entries programmatically, export entries, and delete entries (e.g. to remove spam) from automation steps
- **Rich trigger outputs** — form ID, form name, record ID, state, timestamps, IP, member key, culture, the record's field values as JSON, plus the submitted form's fields exposed individually (bindable as `fields.<alias>` in the expression picker)
- **Sensitive data is respected** — triggers omit fields marked as containing sensitive data; Export Form Entries follows the Forms backoffice export rules (see [Export Form Entries](#export-form-entries))
- **Zero configuration** — triggers and actions are automatically discovered by Umbraco Automate

## Installation

```bash
dotnet add package Umbraco.Forms.Automate
```

No further wiring is required — triggers and actions are auto-discovered by Umbraco Automate.

## Requirements

- .NET 10.0
- Umbraco CMS 18.x
- Umbraco Forms 18.0+
- Umbraco.Automate 18.0+

## Triggers

Fire an Automate flow when something happens in Forms.

| Trigger | Fires when… |
|---|---|
| Form Submitted | A form entry is submitted |
| Form Entry Approved | A form entry is approved |

Both triggers produce a `FormRecordOutput` containing the form ID, form name, record ID, state, timestamps, IP, member key, culture, and the record's field values as JSON. Triggers can be filtered to specific forms via the settings, or left blank to match all forms.

Fields marked in Forms as containing sensitive data are **excluded** from the trigger output — from `fields.<alias>`, from `recordFieldsJson`, and from the fields advertised in the *Insert Binding Expression* picker. Automate persists trigger and step payloads in its own tables with their own retention, so sensitive values are filtered before the event is written rather than after.

When one or more forms are selected in the trigger settings, those forms' fields are additionally exposed as individual `fields.<alias>` outputs in the *Insert Binding Expression* picker (the union of the selected forms' fields), so you can bind directly to `fields.email`, `fields.name`, and so on. Leaving the filter blank matches all forms and lists only the standard outputs above; the submitted form's `fields.<alias>` values are still populated at runtime.

## Actions

Run Forms operations from an Automate flow.

| Action | What it does |
|---|---|
| Submit Form | Programmatically submits a form entry with field values |
| Export Form Entries | Exports form entries as a JSON array (with optional approved-only filter and pagination) |
| Delete Form Entry | Permanently deletes a single form entry, running the form's "on delete" workflows |

### Delete Form Entry permissions

Deleting an entry can't be undone, so Delete Form Entry applies the same Forms permissions as the backoffice. Automate runs actions as the workspace's service account, and that account needs:

- access to the **Forms** section,
- the Forms **Delete entries** permission, and
- access to the form the entry belongs to.

A new service account has no Forms security record, and Forms then denies **Delete entries**, even to an administrator. What to do depends on how Forms manages security:

- **Per-user security (the default):** open the service account under **Forms › Security**. Opening it saves its record, and for an administrator **Delete entries** is on. For any other account, turn **Delete entries** on.
- **User-group security (`ManageSecurityWithUserGroups`):** turn **Delete entries** on for one of the account's user groups. Don't save per-user security for the account, or it stops following its groups.

If any of the three is missing, the step fails with an authorisation error and nothing is deleted.

A typical use is removing spam: start from **Form Submitted**, decide whether the entry is spam, then add Delete Form Entry. Leave its **Form** and **Entry ID** settings blank and it deletes the entry that started the run, whichever of the trigger's forms it came from. Pick a form and set (or bind) the entry ID to delete a different entry. The step's `deleted` output is `false` when there was no stored entry to delete (for example, the form doesn't store entries) or when one of the form's "on delete" workflows cancelled the deletion.

### Export Form Entries

Reads entries from the Forms database, so an entry submitted a moment ago is included. Each entry holds only the form's current fields; fields removed from the form are not exported.

This matches the Forms backoffice export from Forms 18.0.6 (earlier 18.0.x versions still include the member in their own export). For a field marked as containing sensitive data, the value is exported only when the automation's workspace service account is in the CMS *Sensitive data* user group. Otherwise the value reads `This value is hidden.` (or its translation) and `memberKey` is `null`.

Unlike the triggers, which leave sensitive fields out entirely, this action keeps the field and hides its value. Exported values pass through Automate's own tables and logs, so add the service account to the *Sensitive data* group only when that is acceptable.

## How It Works

Umbraco Forms publishes notifications directly through Umbraco CMS's standard notification pipeline, so triggers subscribe to Forms notifications natively — no bridge handlers are required.

## Development

```bash
dotnet restore
dotnet build
dotnet test
```

### Project layout

```
src/
  Umbraco.Forms.Automate/            # Package source (triggers and actions)
tests/
  Umbraco.Forms.Automate.Tests.Unit/
demo/
  Umbraco.Forms.Automate.DemoSite/   # Demo Umbraco site
```

### NuGet feeds

This project uses [central package management](https://learn.microsoft.com/en-us/nuget/consume-packages/Central-Package-Management). The `Umbraco.Automate.*` packages are sourced from the Umbraco Nightly feed via `nuget.config`.

## License

MIT — see [LICENSE](LICENSE) for details.
