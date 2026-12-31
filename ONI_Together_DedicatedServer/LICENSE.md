# ONI Together Dedicated Server License

**Supplemental Dedicated Server Permission, version 1.1 (draft)**

This document adds permissions to the [Lyraedan ONI Together License v1.0](../LICENSE.md) (the "Base License", in packages: `LICENSE-ONI-Together.md`). It covers the dedicated server only. The mod itself stays under the Base License alone.

It has no effect until it is approved as described in section 14.

## 1. Definitions

- **Licensors:** Luke Rapkin (Lyraedan) and every other person who holds copyright in the Covered Materials.
- **Covered Materials:**
  - everything in the `ONI_Together_DedicatedServer` folder, including source code, scripts, packaging files, and documentation, but not the icon and other images,
  - the files in `Shared/Networking/Dedicated`, only as part of the server,
  - changes to these files and works based on them.
- **Server Build:** a compiled program, package, archive, or container image made from the Covered Materials.
- **You:** anyone who uses, changes, or shares the Covered Materials.
- **Operator:** anyone who runs a server.

Not covered are the ONI Together mod, the ONI Together API, the rest of the `Shared` project, all images and logos, anything that belongs to Klei Entertainment or Valve, and third-party software.

## 2. What you may do

As long as you follow this document, the Licensors give you a worldwide, free, non-exclusive permission to:

1. build and run the server,
2. change it,
3. share the source code, changed or unchanged,
4. share and host Server Builds, changed or unchanged,
5. put it into archives, container images, and similar formats.

The official icon may be shared as an unchanged part of an unchanged official build. For everything else in the Covered Materials this permission replaces the limits of the Base License on compiled builds.

Everyone who receives the Covered Materials gets these permissions directly from the Licensors. You may not take them away from others or add limits to them.

If you only run or change the server for yourself and don't share a build, sections 3 and 4 don't apply to you.

## 3. When you share a build

You must:

1. include this license, the Base License, and all third-party notices,
2. offer the complete source code of exactly this build for free, in public, and for as long as you offer the build,
3. name the version or commit it was made from,
4. include what is needed to build it again, without any game files,
5. keep the code readable. No obfuscation, no hidden functions, no malware.

A link to a public repository is enough for points 2 to 4.

## 4. When you share a changed build

You must also:

1. say clearly that it is changed and not official, and who made it,
2. turn off the automatic update or point it to your own releases,
3. put this text where users can see it: "This is an unofficial version of the ONI Together Dedicated Server. It is not made or supported by the ONI Together team, Klei Entertainment, or Valve."

## 5. No money

You may not make money with the server. In particular, you may not:

- sell or rent the server, a Server Build, or access to a running server,
- offer paid slots, ranks, early access, advantages, or any other content for money,
- show advertising on the server or have the server sponsored,
- offer it as a paid game server or as part of a paid product,
- ask for or accept donations for running a server, for access to it, or in return for anything on it.

Allowed are:

- paying for your own computer, a rented general-purpose server, electricity, or internet access,
- videos and streams that show the server being used, as far as Klei allows them.

Exceptions need written permission from the Licensors and, where their rights are affected, from Klei Entertainment. Klei Entertainment itself is not bound by this section.

## 6. Game files and game ownership

You may not share, upload, or bundle files of the game, its DLC, Unity, or Steam. This includes `Assembly-CSharp.dll`, `Assembly-CSharp-firstpass.dll`, and changed or publicized copies of them.

Every player needs their own legal copy of Oxygen Not Included and of every DLC the colony uses. You may not use or change the server to get around this or any other ownership check.

## 7. Mods and saves on the server

The server can store mods and colonies and send them to players. The Operator decides what is uploaded and is responsible for it.

An Operator may only offer a mod for download if its author allows that. If the author has not said anything, the answer is no. Then players have to get the mod from its original source. Paid mods and mods that get around ownership checks may not be offered at all.

This license gives no rights to mods or saves made by others.

## 8. Players and their data

The server can process IP addresses, player names, and Discord names and IDs. The Operator is responsible for handling them lawfully and for informing players where the law requires it. The Licensors don't run these servers and don't receive this data through them.

## 9. Klei, Valve, and other third parties

This license only covers what the Licensors own. It gives no rights to Oxygen Not Included, to names and logos, to Steam, or to any service or protocol of Klei or Valve.

You must follow the rules that apply to you, for example:

- the Oxygen Not Included EULA,
- Klei's Player Creation Guidelines and its General Mod and UGC Guidelines,
- the Steam Subscriber Agreement and the terms of Steam's web services.

If one of these rules forbids something, this license doesn't allow it. This document is not the written consent of Valve that section 2.G of the Steam Subscriber Agreement requires in some cases. You may not change the server so that it imitates or redirects network protocols of Valve or Klei.

Third-party software keeps its own license, see [THIRD_PARTY_NOTICES.md](THIRD_PARTY_NOTICES.md).

## 10. Names

You may use the names "ONI Together" and "Oxygen Not Included" only to say truthfully what the server is or works with. Don't suggest that Lyraedan, the ONI Together team, Klei, or Valve made, run, checked, or support your version or your server. Don't remove copyright notices, and don't claim work of others as your own.

## 11. Contributions

If you submit a change to the Covered Materials to the official project, you allow the Licensors and everyone else to use it under this document and the Base License. You keep your copyright. You confirm that you have the right to submit it. The rules for contributions in the Base License still apply, including the one about generative AI.

## 12. If you break the rules

Your permission ends automatically if you break this document. It comes back if you fix the problem within 14 days after you learned about it, for example through a message from a Licensor.

There is no such period for selling the server, sharing game files, getting around ownership checks, or spreading malware, and also not for breaking the same rule again. Then only a Licensor can give the permission back, in writing.

When your permission ends, you must stop using and sharing the server and take your downloads offline. People who got the server from you keep their permission as long as they follow the rules themselves. Sections 6 to 10, 13, and 15 still apply afterwards.

## 13. No warranty

The server is provided "AS IS", without warranty of any kind. As far as the law allows, the Licensors are not liable for any damage, including lost saves, downtime, and claims between Operators, players, and third parties. Nothing here limits liability that can't be limited by law, for example for intent.

## 14. Approval

This document takes effect once both of these are done:

1. Luke Rapkin (Lyraedan) approved it himself, in a comment or review on the pull request that adds it, or in writing.
2. Every other person whose work is in the Covered Materials and whose permission is needed has agreed in the same way.

Merging the pull request into the official repository counts as approval by Lyraedan.

| Copyright holder | Part | Approval |
|---|---|---|
| Luke Rapkin (Lyraedan) | project owner, first version of the server | open |
| Malionaro | most of the current server and the relay protocol | open |
| Cappecasper03 | single lines in the server | open, if needed |

The date it takes effect is the date of the last approval that is needed. Until then only the Base License applies.

## 15. General

- **Order:** if this document and the Base License contradict each other, this document counts for the Covered Materials. Everything it doesn't mention follows the Base License.
- **New versions:** the Licensors may publish new versions of this document. A new version only applies to server versions released after it. What you were allowed to do with an older version stays allowed.
- **Invalid parts:** if one part is not valid, the rest still applies.
- **No waiver:** if a Licensor doesn't act on a violation, that is not a permission.
- **Law:** the law of the country where Luke Rapkin lives applies. Rights that the law of your own country gives you as a consumer and that can't be excluded are not affected.
- **Language:** the English version counts. Translations are only for information.

This is a source-available license, not an open source license.
