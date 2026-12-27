---
status: "proposed"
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

Preferred by the owner: "Unsplash API". It is not accepted yet, because the [Unsplash guideline on replicating Unsplash](https://help.unsplash.com/en/articles/2511257-guideline-replicating-unsplash) names wallpaper applications as something the API may not be used for.

Until this is settled, the app uses the Bing feed.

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
