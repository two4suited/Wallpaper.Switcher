---
status: "rejected"
date: 2026-12-26
decision-makers: Brian Sheridan
---

# Use Unsplash as the image source

## Context and Problem Statement

The app needs a new photo of an interesting place every day. Which service should supply it?

## Considered Options

* Unsplash API
* Bing daily image feed

## Decision Outcome

"Unsplash API" was preferred but rejected, because the [Unsplash guideline on replicating Unsplash](https://help.unsplash.com/en/articles/2511257-guideline-replicating-unsplash) names wallpaper applications as something the API may not be used for.

See [ADR-0003](0003-offer-several-free-sources.md) for what replaced it.

### Consequences

* Good, because Unsplash can be searched for the kinds of places wanted.
* Bad, because a wallpaper app conflicts with the API guidelines, so the key could be refused or revoked.
* Bad, because each user needs an access key, which must not be committed to this public repository.

## Pros and Cons of the Options

### Unsplash API

* Good, because photos can be chosen by search terms.
* Bad, because of the guideline above and the need for a key.

### Bing daily image feed

* Good, because it needs no key.
* Bad, because the feed is unofficial and the subject can't be chosen.
