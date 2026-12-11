package com.capshots.signin;

import android.app.Activity;
import android.os.CancellationSignal;

import androidx.credentials.Credential;
import androidx.credentials.CredentialManager;
import androidx.credentials.CredentialManagerCallback;
import androidx.credentials.CustomCredential;
import androidx.credentials.GetCredentialRequest;
import androidx.credentials.GetCredentialResponse;
import androidx.credentials.exceptions.GetCredentialCancellationException;
import androidx.credentials.exceptions.GetCredentialException;

import com.google.android.libraries.identity.googleid.GetSignInWithGoogleOption;
import com.google.android.libraries.identity.googleid.GoogleIdTokenCredential;

import java.util.concurrent.Executor;
import java.util.concurrent.Executors;
import java.util.concurrent.atomic.AtomicReference;

// Sign in with Google for GoogleSignIn.cs: shows Credential Manager's Google sheet and keeps the
// result for poll(): "token:<id token>", "cancel:" or "error:<message>".
public final class GoogleSignInBridge {
    private static final AtomicReference<String> result = new AtomicReference<>("");
    private static final Executor executor = Executors.newSingleThreadExecutor();

    public static String poll() {
        return result.getAndSet("");
    }

    public static void signIn(final Activity activity, final String webClientId) {
        result.set("");
        activity.runOnUiThread(new Runnable() {
            @Override
            public void run() {
                try {
                    GetSignInWithGoogleOption option = new GetSignInWithGoogleOption.Builder(webClientId).build();
                    GetCredentialRequest request = new GetCredentialRequest.Builder().addCredentialOption(option).build();
                    CredentialManager.create(activity).getCredentialAsync(activity, request, new CancellationSignal(),
                        executor,
                        new CredentialManagerCallback<GetCredentialResponse, GetCredentialException>() {
                            @Override
                            public void onResult(GetCredentialResponse response) {
                                Credential credential = response.getCredential();
                                if (credential instanceof CustomCredential
                                    && GoogleIdTokenCredential.TYPE_GOOGLE_ID_TOKEN_CREDENTIAL.equals(credential.getType())) {
                                    result.set("token:" + GoogleIdTokenCredential.createFrom(((CustomCredential) credential).getData()).getIdToken());
                                } else {
                                    result.set("error:unexpected credential " + credential.getType());
                                }
                            }

                            @Override
                            public void onError(GetCredentialException e) {
                                result.set(e instanceof GetCredentialCancellationException ? "cancel:" : "error:" + e.getMessage());
                            }
                        });
                } catch (Exception e) {
                    result.set("error:" + e.getMessage());
                }
            }
        });
    }
}
