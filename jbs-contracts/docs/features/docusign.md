# Feature (later): signing with DocuSign

Status: **design agreed with Jeff (D-148, 2 Dec 2026), not built.** Waiting on JBS IT: approval for contract documents to go to
DocuSign (a cloud service, an exception to "JBS data stays on JBS servers"), and the DocuSign details below. Until then signing works
as now: sign outside the app, add the Signed copy, then Send for approval.

## What people get

In the **Signing** stage the owner clicks **Send with DocuSign** and chooses:
- **Supplier signer**: one of the supplier's contacts (name and email), or a new one.
- **JBS signer**: one of the **authorised JBS signatories** an admin keeps (see below).
- The agreement document to send (the latest draft or agreement on the contract; the owner can pick another).

Then, with no further clicks:
1. **Envelope 1 goes to the supplier** with the agreement. The contract shows **With the supplier to sign**.
2. When the supplier has signed, the app saves the **supplier-signed agreement** on the contract and **sends envelope 2 to the JBS
   signer by itself**: the supplier-signed agreement plus the contract's **Internal sign-off** documents. The supplier never sees
   the internal documents. The contract shows **With JBS to sign**.
3. When JBS has signed, the app saves the **fully signed agreement as the Signed copy**, with both DocuSign certificates of
   completion, and emails the owner and backup: signed by both sides, send it for approval. Approval then works as today.
4. **Declined, voided or expired:** the contract shows why (DocuSign's reason), the owner and backup are emailed, and the owner can
   send again. The owner can also **Void** an envelope that's out, or **Resend** the email.

Every step is in the contract's Activity (sent, supplier signed, sent to JBS, JBS signed, declined, voided), with who and when.

## Authorised JBS signatories (admin list)

An admin keeps the list: person (from People), and optionally a **delegation limit** (contract value up to). The owner can only pick
someone whose limit covers the contract's value. Changes are audited.

## How it works underneath

- **DocuSign eSignature REST API**, sending as one central DocuSign user (for example a contracts mailbox) through the JWT grant: an
  integration key and an RSA private key, kept on each server as a secret, never in the repository.
- **The app calls out only.** A background job checks open envelopes every 15 minutes (and when someone opens the contract), so no
  inbound internet access to the JBS servers is needed. DocuSign Connect (instant webhooks) could come later if IT opens a route in.
- **Envelope 2 is created by the app** as soon as it sees envelope 1 completed, with the signed PDF downloaded from envelope 1.
- **QA uses a DocuSign developer (sandbox) account**, so testing never sends real envelopes; Production uses JBS's real account.
- Nothing else changes: the stage rules, locks, approval and audit stay as they are.

## What JBS needs to provide before it's built

1. IT and security approval for contract documents, signer names and emails to go to DocuSign.
2. A DocuSign account with API access, and an admin who can create an **integration key** (with an RSA key pair) and grant consent.
3. The **sending account**: the DocuSign user envelopes are sent from.
4. **Network:** QA and Production servers able to reach DocuSign over HTTPS (account-d.docusign.com and demo.docusign.net for the
   sandbox; account.docusign.com and JBS's DocuSign API host for Production).
5. A **DocuSign developer sandbox account** for QA.
6. The first list of authorised JBS signatories, with any delegation limits.
