# PLC tag and user-constant comments on TIA Portal V21.1

## Setup

The [issue #307](https://github.com/Czarnak/tia-portal-mcp/issues/307) check used a Debug
build of the implementation committed as `ebf66382` over MCP stdio in read-write mode and
the installed V21 API under Portal V21.1.
The client bound by project path and process ID to an already open standalone project.
The project name and existing engineering data are withheld.

An independent Openness inspection found two active languages, `en-US` and `pl-PL`. All three
CPUs were offline. The test read the baseline inventory for `PLC/SlashTest` and used a uniquely
named temporary root table, a Bool tag and an Int user constant. Response budgets were raised
to one million characters each. Each structured response matched the JSON in its text content.

## Results

| Action | Observed result |
| --- | --- |
| Preview table creation and both member creates | Four language changes had a null current value. A fresh inventory still matched the baseline. |
| Create the table, then both members with comments | Both writes succeeded. The default table read omitted comments. An opt-in read returned both translations on each member, including Polish characters and leading and trailing spaces. |
| Preview one translation per member | The tag's Polish text changed from `Przycisk startu` to `Załącz` in the preview. The constant's English text changed from `Limit` to `Rate`. A fresh read still showed the originals. |
| Apply by preview ID | Both items succeeded. The tag reported `tagState` with no differences and the constant reported `trusted`. Fresh reads confirmed both changes and both omitted translations. |
| Preview and apply empty text | Clearing English on the tag and Polish on the constant returned empty strings for just those entries. The tag retained `Załącz` and the constant retained `Rate`. |
| Request a tag rename and English plus inactive German text | The item failed with `target_not_found` and the next item was skipped. Fresh reads confirmed the original name and all four previous texts. |
| Create a tag and a user constant in separate calls with inactive German text | Each call failed with `target_not_found`. A fresh read including all comments matched the table from before the calls. |
| Rename the tag and change its English text, then update the constant's value and Polish text | Fresh reads confirmed the new name, the new value of `43`, both requested translations and both retained translations. |

## Cleanup and limits

Before removing the temporary table, the client checked its name, non-default status and
member names. A fresh inventory for the selected PLC matched the baseline. Openness still
reported the project as modified after cleanup. The project remained open and unsaved.
The active languages were unchanged and all CPUs remained offline.

The run covers an offline engineering project with two active languages. It does not qualify
V21 itself, performance on large tables, persistence after save and reopen, or a native
failure midway through a series of translation setters. No compile, download, connection
change or hardware action ran.
