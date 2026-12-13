import assert from 'node:assert/strict';
import { test } from 'node:test';
import { parsePaymentCallback, trustedKartikUrl } from './paymentRouting.ts';

const id = '0192f3a1-6b7c-7d8e-9f01-23456789abcd';
test('Kartik callback retains exact external order identity and treats status only as a hint', () => {
  assert.deepEqual(parsePaymentCallback(new URLSearchParams({ paymentId: id, orderId: 'luca-my-store-live-42', status: 'paid' })), {
    authority: id, orderId: 42, externalOrderId: 'luca-my-store-live-42', providerCode: 'Kartik', status: 'paid',
  });
  assert.equal(parsePaymentCallback(new URLSearchParams({ paymentId: id, orderId: 'luca-my-store-test-42' })), null);
  assert.equal(parsePaymentCallback(new URLSearchParams('paymentId=' + id + '&orderId=luca-my-store-live-42&orderId=luca-my-store-live-43')), null);
  assert.equal(parsePaymentCallback(new URLSearchParams({ paymentId: id, orderId: 'luca-my-store-live-2147483648' })), null);
});
test('legacy callback remains supported', () => {
  assert.deepEqual(parsePaymentCallback(new URLSearchParams({ Authority: 'legacy-id', Status: 'OK', orderId: '42' })), {
    authority: 'legacy-id', status: 'OK', orderId: 42,
  });
});
test('only exact hosted Kartik URL is allowed', () => {
  assert.equal(trustedKartikUrl('https://panel.kartik.club/p/Ab_123'), true);
  for (const url of ['http://panel.kartik.club/p/Ab_123', 'https://panel.kartik.club.evil.test/p/Ab_123',
    'https://panel.kartik.club/p/Ab_123?next=evil', 'https://user@panel.kartik.club/p/Ab_123',
    'https://panel.kartik.club/p/%41', 'https://panel.kartik.club/p/../Ab_123'])
    assert.equal(trustedKartikUrl(url), false, url);
});
