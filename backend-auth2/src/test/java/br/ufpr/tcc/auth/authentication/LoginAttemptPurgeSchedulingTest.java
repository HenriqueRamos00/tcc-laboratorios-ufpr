package br.ufpr.tcc.auth.authentication;

import static org.assertj.core.api.Assertions.assertThat;

import org.junit.jupiter.api.Test;
import org.springframework.boot.test.context.runner.ApplicationContextRunner;
import org.springframework.boot.test.context.runner.WebApplicationContextRunner;
import org.springframework.scheduling.annotation.ScheduledAnnotationBeanPostProcessor;

class LoginAttemptPurgeSchedulingTest {

    @Test
    void theMigrationJobWithoutWebServerSchedulesNothingAndCanFinish() {
        new ApplicationContextRunner().withUserConfiguration(LoginAttemptPurgeScheduling.class)
                .run(context -> assertThat(context).hasNotFailed()
                        .doesNotHaveBean(ScheduledAnnotationBeanPostProcessor.class));
    }

    @Test
    void theWebServiceSchedulesThePurge() {
        new WebApplicationContextRunner().withUserConfiguration(LoginAttemptPurgeScheduling.class)
                .run(context -> assertThat(context).hasNotFailed()
                        .hasSingleBean(ScheduledAnnotationBeanPostProcessor.class));
    }
}
